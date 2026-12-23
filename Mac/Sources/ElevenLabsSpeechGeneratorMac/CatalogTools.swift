import AppKit
import CoreAudio
import Foundation

extension CatalogItem {
    var hasVoiceID: Bool { !id.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty }

    var addBlockedReason: String? {
        switch string("add_blocked_reason").trimmingCharacters(in: .whitespacesAndNewlines) {
        case "": return nil
        case "custom_rates_disabled_by_workspace": return "This workspace does not allow voices with custom rates. Choose another voice or ask a workspace administrator to enable custom rates."
        default: return "This workspace cannot add this voice. Choose another voice."
        }
    }

    var voiceDetails: String {
        let heading = (addBlockedReason.map { $0 + "\n" } ?? "") + "Voice ID: " + (hasVoiceID ? id : "Unavailable")
        let description = data["description"] as? String ?? string("text")
        return description.isEmpty ? heading : heading + "\n" + description
    }

    @MainActor func copyVoiceID(to pasteboard: NSPasteboard) -> Bool {
        guard hasVoiceID else { return false }
        pasteboard.clearContents()
        return pasteboard.setString(id, forType: .string)
    }
}

extension AppModel {
    func openTool(_ kind: ToolKind) { guard !busy, kind != .dialogue || project.mode == .dialogue else { return }; if kind == .clone { cloneCreated = false; cloneStatus = "Ready. Add samples and confirm consent before creating a voice." }; tool = kind; catalog = []; selectedCatalog = []; catalogPages = CatalogPagination(); search = ""; if [.voices, .history, .dictionaries].contains(kind) { refreshTool() } }
    var catalogPageContext: String { "\(tool?.rawValue ?? "")\n\(sharedVoices)\n\(search)" }
    func refreshTool(next: Bool = false) {
        loadCatalogPage(next ? .next : .refresh)
    }
    func loadCatalogPage(_ move: CatalogPageMove) {
        let scope = catalogPageContext
        guard !busy, let kind = tool, let page = catalogPages.request(move, scope: scope) else { return }
        let searchText = search, query = Self.escape(search), shared = sharedVoices
        if kind == .voices { voiceAudition.stop() }
        run("Loading \(kind.rawValue)") {
            let path: String
            switch kind {
            case .voices: path = shared ? "/v1/shared-voices?page_size=100&search=\(query)" + (page.isEmpty ? "" : "&page=\(page)") : "/v2/voices?page_size=100&search=\(query)" + (page.isEmpty ? "" : "&next_page_token=\(Self.escape(page))")
            case .history: path = "/v1/history?page_size=100" + (page.isEmpty ? "" : "&start_after_history_item_id=\(Self.escape(page))")
            default: path = "/v1/pronunciation-dictionaries?page_size=100" + (page.isEmpty ? "" : "&cursor=\(Self.escape(page))")
            }
            let d = try Self.object(await self.service().get(path))
            let key = kind == .history ? "history" : kind == .dictionaries ? "pronunciation_dictionaries" : "voices"
            let id = kind == .history ? "history_item_id" : kind == .dictionaries ? "id" : "voice_id"
            var items = Self.items(d, key, id: id)
            if kind == .history { items = items.filter { HistoryRecord.matches($0.data, query: searchText) }.map { x in var i = x; i.name = HistoryRecord.label(x.data); return i } }
            self.catalog = items; self.selectedCatalog = []
            let more = d["has_more"] as? Bool == true
            let following = !more ? "" : kind == .history ? d["last_history_item_id"] as? String ?? Self.items(d, key, id: id).last?.id ?? "" : kind == .dictionaries ? d["next_cursor"] as? String ?? "" : shared ? String((Int(page) ?? 0) + 1) : d["next_page_token"] as? String ?? ""
            self.catalogPages.commit(move, scope: scope, page: page, following: following)
        }
    }
    var catalogSelection: CatalogItem? { catalog.first { selectedCatalog.contains($0.id) } }
    func useVoice() {
        guard let item = catalogSelection else { return }
        if let reason = item.addBlockedReason { showResult("Cannot add voice", reason); return }
        if !sharedVoices { project.voiceId = item.id; if !voices.contains(where: { $0.id == item.id }) { voices.append(item) }; tool = nil; return }
        guard confirm("Add voice", "Add this shared voice to your ElevenLabs account?") else { return }
        run("Adding shared voice") {
            let d = try Self.object(await self.service().post("/v1/voices/add/\(Self.escape(item.string("public_owner_id")))/\(Self.escape(item.id))", body: ["new_name": item.name]))
            guard let id = d["voice_id"] as? String else { throw SpeechError.response("The service returned no voice ID.") }
            self.voices.append(CatalogItem(id: id, name: item.name, data: item.data)); self.project.voiceId = id; self.tool = nil
        }
    }
    func previewVoice() {
        voiceAudition.toggle(catalogSelection)
    }
    func catalogVoiceChanged() {
        guard tool == .voices else { return }
        voiceAudition.select(catalogSelection, automatic: preferences.autoPreviewVoices == true)
    }
    var canRenameVoice: Bool { !busy && !sharedVoices && VoiceNames.canRename(catalogSelection) }
    func renameVoice() {
        guard canRenameVoice, let voice = catalogSelection,
              let value = ask("Rename voice", message: "New voice name", initial: voice.name) else { return }
        let name: String
        do { name = try VoiceNames.validate(value) } catch { showResult("Could not rename voice", error.localizedDescription); return }
        guard name != voice.name else { return }
        run("Renaming voice") {
            try await VoiceNames.rename(voice, to: name, service: self.service())
            for index in self.catalog.indices where self.catalog[index].id == voice.id { self.catalog[index].name = name; self.catalog[index].data["name"] = name }
            for index in self.voices.indices where self.voices[index].id == voice.id { self.voices[index].name = name; self.voices[index].data["name"] = name }
        }
    }
    var canPreviewSelectedVoice: Bool { !busy && project.mode.needsVoice && VoicePreview.url(voices.first { $0.id == project.voiceId }) != nil }
    func previewSelectedVoice() { if canPreviewSelectedVoice { playVoicePreview(voices.first { $0.id == project.voiceId }) } }
    private func playVoicePreview(_ voice: CatalogItem?) {
        guard let url = VoicePreview.url(voice) else { showResult("Voice preview", "No preview is available."); return }
        guard !busy else { return }
        stop(); for file in previewFiles { try? FileManager.default.removeItem(at: file) }; previewFiles = []
        run("Downloading preview") {
            let (file, response) = try await URLSession.shared.download(for: URLRequest(url: url, timeoutInterval: 30))
            defer { try? FileManager.default.removeItem(at: file) }
            let size = try file.resourceValues(forKeys: [.fileSizeKey]).fileSize ?? 0
            guard (response as? HTTPURLResponse)?.statusCode == 200, response.url?.scheme == "https", size > 0, size <= 20 * 1024 * 1024 else { throw SpeechError.response("The preview could not be downloaded.") }
            try Task.checkCancellation()
            let target = FileManager.default.temporaryDirectory.appendingPathComponent("SpeechPreview-\(UUID().uuidString).mp3")
            try FileManager.default.moveItem(at: file, to: target); self.previewFiles.append(target); self.play(target)
        }
    }
    func deleteVoice() {
        guard let x = catalogSelection, !sharedVoices, confirm("Delete voice", "Permanently delete '\(x.name)' from your ElevenLabs account?") else { return }
        run("Deleting voice") { try await self.service().delete("/v1/voices/\(Self.escape(x.id))"); self.catalog.removeAll { $0.id == x.id }; self.voices.removeAll { $0.id == x.id } }
    }
    func historyDownload(play: Bool = false) {
        guard let x = catalogSelection else { return }; let folder = URL(fileURLWithPath: preferences.outputFolder)
        var target = SpeechFiles.next(folder: folder, stem: x.name, ext: ".wav")
        if !play { let panel = NSSavePanel(); panel.nameFieldStringValue = target.lastPathComponent; guard panel.runModal() == .OK, let url = panel.url else { return }; target = url }
        run("Downloading history audio") { let data = try await self.service().historyAudio(x.id); try FileManager.default.createDirectory(at: target.deletingLastPathComponent(), withIntermediateDirectories: true); try data.write(to: target, options: .atomic); if play { self.play(target) } }
    }
    func applyDictionaries() {
        guard selectedCatalog.count <= 3 else { showResult("Pronunciation dictionaries", "Select up to three dictionaries."); return }
        project.dictionaries = catalog.filter { selectedCatalog.contains($0.id) }.map { DictionaryLocator(pronunciation_dictionary_id: $0.id, version_id: $0.string("latest_version_id")) }; tool = nil
    }
    func importDictionary() {
        let panel = NSOpenPanel(); guard panel.runModal() == .OK, let url = panel.url, let name = ask("Import pronunciation dictionary", message: "Dictionary name", initial: url.deletingPathExtension().lastPathComponent), !name.isEmpty else { return }
        run("Importing dictionary") { _ = try await self.service().upload("/v1/pronunciation-dictionaries/add-from-file", fields: ["name": name], files: [("file", url)]); self.log("Dictionary imported. Refresh the list to use it.") }
    }
    func exportDictionary() {
        guard let x = catalogSelection else { return }; let panel = NSSavePanel(); panel.nameFieldStringValue = SpeechFiles.stem(x.name) + ".pls"; guard panel.runModal() == .OK, let url = panel.url else { return }
        run("Exporting dictionary") { let data = try await self.service().get("/v1/pronunciation-dictionaries/\(Self.escape(x.id))/\(Self.escape(x.string("latest_version_id")))/download"); try data.write(to: url, options: .atomic) }
    }
    func dictionaryRule(create: Bool, word: String, pronunciation: String, type: String) {
        guard !word.isEmpty, !pronunciation.isEmpty else { showResult("Pronunciation rule", "Enter the original text and its pronunciation."); return }
        var rule: [String: Any] = ["string_to_replace": word, "type": type == "Alias" ? "alias" : "phoneme"]
        if type == "Alias" { rule["alias"] = pronunciation } else { rule["phoneme"] = pronunciation; rule["alphabet"] = type == "IPA phoneme" ? "ipa" : "cmu" }
        if create {
            guard let name = ask("Create dictionary", message: "Dictionary name"), !name.isEmpty else { return }
            run("Creating dictionary") { _ = try await self.service().post("/v1/pronunciation-dictionaries/add-from-rules", body: ["name": name, "rules": [rule]]); self.log("Dictionary created. Refresh the list to use it.") }
        } else if let x = catalogSelection {
            run("Adding pronunciation rule") { _ = try await self.service().post("/v1/pronunciation-dictionaries/\(Self.escape(x.id))/add-rules", body: ["rules": [rule]]); self.log("Rule added. Refresh the dictionary version before applying it.") }
        }
    }
    func clone(name: String, description: String, samples: [URL], consent: Bool) {
        guard consent, !name.isEmpty, !samples.isEmpty else { showResult("Cannot clone", "Enter a name, add samples, and confirm that you have the rights and consent."); return }
        guard confirm("Create voice", "Upload these samples and create a voice in your account?") else { return }
        run("Cloning voice") {
            self.cloneUploading = true; defer { self.cloneUploading = false }
            do {
                _ = try await self.service().upload("/v1/voices/add", fields: ["name": name, "description": description], files: samples.map { ("files", $0) }, progress: { message in
                    Task { @MainActor in if self.cloneUploading { self.cloneStatus = message } }
                })
                self.cloneCreated = true; self.cloneStatus = "Voice created successfully. It has been added to your account."; self.log(self.cloneStatus)
            } catch {
                self.cloneStatus = "The request did not complete locally. If the upload reached ElevenLabs, the voice may still have been created. Check your voice library before trying again.\n" + error.localizedDescription
                throw error
            }
        }
    }
}

enum AudioDevices {
    static func list() -> [CatalogItem] {
        var address = AudioObjectPropertyAddress(mSelector: kAudioHardwarePropertyDevices, mScope: kAudioObjectPropertyScopeGlobal, mElement: kAudioObjectPropertyElementMain), size: UInt32 = 0
        guard AudioObjectGetPropertyDataSize(AudioObjectID(kAudioObjectSystemObject), &address, 0, nil, &size) == noErr else { return [] }
        var ids = [AudioObjectID](repeating: 0, count: Int(size) / MemoryLayout<AudioObjectID>.size)
        guard AudioObjectGetPropertyData(AudioObjectID(kAudioObjectSystemObject), &address, 0, nil, &size, &ids) == noErr else { return [] }
        return ids.compactMap { id in
            var stream = AudioObjectPropertyAddress(mSelector: kAudioDevicePropertyStreams, mScope: kAudioDevicePropertyScopeOutput, mElement: kAudioObjectPropertyElementMain), bytes: UInt32 = 0
            guard AudioObjectGetPropertyDataSize(id, &stream, 0, nil, &bytes) == noErr, bytes > 0 else { return nil }
            func string(_ selector: AudioObjectPropertySelector) -> String? {
                var a = AudioObjectPropertyAddress(mSelector: selector, mScope: kAudioObjectPropertyScopeGlobal, mElement: kAudioObjectPropertyElementMain), s = UInt32(MemoryLayout<Unmanaged<CFString>?>.size)
                let value = UnsafeMutablePointer<Unmanaged<CFString>?>.allocate(capacity: 1); value.initialize(to: nil)
                defer { value.deinitialize(count: 1); value.deallocate() }
                guard AudioObjectGetPropertyData(id, &a, 0, nil, &s, value) == noErr else { return nil }; return value.pointee?.takeRetainedValue() as String?
            }
            guard let uid = string(kAudioDevicePropertyDeviceUID), let name = string(kAudioObjectPropertyName) else { return nil }; return CatalogItem(id: uid, name: name)
        }
    }
}
