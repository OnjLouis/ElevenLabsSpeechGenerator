import AppKit
import SwiftUI

struct ToolView: View {
    @ObservedObject var model: AppModel
    let kind: ToolKind
    @State private var name = ""
    @State private var description = ""
    @State private var word = ""
    @State private var pronunciation = ""
    @State private var ruleType = "Alias"
    @State private var samples: [URL] = []
    @State private var consent = false
    @State private var lines: [DialogueLine] = []
    @State private var selectedLine: UUID?
    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text(title).font(.headline)
            content
            HStack { Spacer(); if model.busy { Button(kind == .dubbing ? "Stop Waiting" : "Cancel Request", action: model.cancel).accessibilityHint(kind == .dubbing ? "Stop monitoring. Accepted jobs may continue and spend credits." : "Cancel the active request.") }; Button("Close") { model.tool = nil }.disabled(model.busy).keyboardShortcut(.cancelAction).accessibilityHint("Close this window.") }
        }.padding(20).onAppear { lines = model.project.dialogue; selectedLine = lines.first?.id }
            .onChange(of: lines.map(\.text)) { _, _ in updateTagLimit() }
            .onChange(of: selectedLine) { _, _ in updateTagLimit() }
            .onDisappear { if kind == .dialogue { model.dialogueTextView = nil }; if kind == .voices { model.voiceAudition.stop() } }
            .interactiveDismissDisabled(model.busy).onExitCommand { if model.busy { model.cancel() } else { model.tool = nil } }
    }
    private var title: String { switch kind { case .voices: return "Voice library"; case .history: return "Generation history"; case .dictionaries: return "Pronunciation dictionaries"; case .clone: return "Clone voice"; case .dialogue: return "Dialogue"; case .voiceSettings: return "Voice settings"; case .settings: return "Settings"; case .dubbing: return "Automatic dubbing" } }
    @ViewBuilder private var content: some View {
        switch kind {
        case .dialogue: dialogue
        case .voiceSettings: voiceSettings
        case .clone: clone
        case .voices, .history, .dictionaries: catalog
        case .settings: SettingsView(model: model)
        case .dubbing: DubbingView(model: model)
        }
    }
    private var catalog: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack {
                TextField("Search", text: $model.search).accessibilityHint("Search voices, history or dictionary names.")
                if kind == .voices { Toggle("Shared Voice Library", isOn: $model.sharedVoices).accessibilityHint("Search public voices instead of your account voices.") }
                Button("Refresh") { model.refreshTool() }.disabled(model.busy).accessibilityHint("Reload results from the first page using the current search and catalogue choice.")
                Button("Previous Page") { model.loadCatalogPage(.previous) }.disabled(model.busy || !model.catalogPages.canPrevious(model.catalogPageContext)).accessibilityHint("Return to the preceding page of results.")
                Button("Next Page") { model.refreshTool(next: true) }.disabled(model.busy || !model.catalogPages.canNext(model.catalogPageContext)).accessibilityHint("Load more catalogue results where available.")
            }
            List(model.catalog, selection: $model.selectedCatalog) { Text($0.name).tag($0.id) }.accessibilityLabel(title).accessibilityHint(kind == .dictionaries ? "Select up to three dictionaries to use for speech." : kind == .voices ? "Return or Command+P starts or stops the selected preview." : "Choose an item.").frame(minHeight: 180)
                .onChange(of: model.selectedCatalog) { _, _ in if kind == .voices { model.catalogVoiceChanged() } }
                .onKeyPress(.return) { if kind == .voices { model.previewVoice(); return .handled }; return .ignored }
            if let x = model.catalogSelection {
                KeyboardTextView(text: .constant(kind == .history ? HistoryRecord.details(x.data) : kind == .voices ? x.voiceDetails : (x.data["description"] as? String ?? x.string("text"))), editable: false, accessibilityLabel: "Details", accessibilityHelp: kind == .voices ? "Voice ID, description and any restriction on adding the selected voice." : "Details for the selected item.", onTab: { NSApp.keyWindow?.selectNextKeyView(nil) }, onBackTab: { NSApp.keyWindow?.selectPreviousKeyView(nil) }, onReady: { _ in }).frame(height: 80)
            }
            if kind == .voices {
                Button("Copy Voice ID") {
                    guard !model.busy, let voice = model.catalogSelection, voice.hasVoiceID else { return }
                    guard voice.copyVoiceID(to: .general) else { model.showResult("Could not copy voice ID", "Try again, or copy the ID from Details."); return }
                    if let window = NSApp.keyWindow {
                        NSAccessibility.post(element: window, notification: .announcementRequested,
                            userInfo: [.announcement: "Voice ID copied.", .priority: NSAccessibilityPriorityLevel.medium.rawValue])
                    }
                }
                .disabled(model.busy || model.catalogSelection?.hasVoiceID != true)
                .keyboardShortcut("c", modifiers: [.command, .shift])
                .accessibilityHint("Command+Shift+C. Copy only the selected voice ID without changing your selection or adding the voice to your account.")
            }
            HStack {
                if kind == .voices {
                    Button("Use Voice", action: model.useVoice).accessibilityHint("Select this voice. Adding a shared voice to your account requires confirmation.")
                    Button("Preview / Stop", action: model.previewVoice).keyboardShortcut("p", modifiers: .command).accessibilityHint("Command+P. Start or stop the existing preview without generating audio. Return does the same in the voice list.")
                    Toggle("Automatically Preview Selected Voices", isOn: Binding(get: { model.preferences.autoPreviewVoices == true }, set: { value in model.preferences.autoPreviewVoices = value; model.preferences.save(); model.catalogVoiceChanged() }))
                        .accessibilityHint("Audition voices as you select them. This preference is saved. Voices without a preview remain silent.")
                        .onChange(of: model.sharedVoices) { _, _ in model.voiceAudition.stop() }
                    Button("Rename Voice...", action: model.renameVoice).disabled(!model.canRenameVoice).accessibilityHint("Change the account name without changing the voice ID, samples or settings. Only voices your account owns can be renamed; Voices Write permission is required.")
                    Button("Delete Voice", action: model.deleteVoice).disabled(model.sharedVoices).accessibilityHint("Permanently remove this account voice after confirmation.")
                }
                if kind == .history { Button("Download") { model.historyDownload() }.accessibilityHint("Save the selected existing recording locally."); Button("Play") { model.historyDownload(play: true) }.accessibilityHint("Download and play this existing recording without generating it again.") }
                if kind == .dictionaries { Button("Use Selected", action: model.applyDictionaries).accessibilityHint("Use up to three selected dictionaries for speech."); Button("Import PLS...", action: model.importDictionary).accessibilityHint("Upload a lexicon file to create an account dictionary."); Button("Export PLS...", action: model.exportDictionary).accessibilityHint("Save the selected dictionary as a local lexicon file.") }
            }.disabled(model.busy)
            if kind == .dictionaries {
                HStack { TextField("Original text", text: $word).accessibilityHint("The word or phrase to replace."); TextField("Pronunciation", text: $pronunciation).accessibilityHint("The replacement alias or phoneme sequence."); Picker("Rule Type", selection: $ruleType) { ForEach(["Alias", "IPA phoneme", "CMU phoneme"], id: \.self) { Text($0).tag($0) } }.accessibilityHint("Choose an alias, IPA, or CMU phoneme rule.") }
                HStack { Button("Create Dictionary...") { model.dictionaryRule(create: true, word: word, pronunciation: pronunciation, type: ruleType) }; Button("Add Rule") { model.dictionaryRule(create: false, word: word, pronunciation: pronunciation, type: ruleType) }.disabled(model.catalogSelection == nil) }.disabled(model.busy)
            }
        }
    }
    private var clone: some View {
        VStack(alignment: .leading, spacing: 12) {
            VStack(alignment: .leading, spacing: 12) {
            TextField("Voice name", text: $name).accessibilityHint("Name for the cloned voice in your account.")
            TextField("Voice description", text: $description).accessibilityHint("Optional description of the voice.")
            List(samples, id: \.self) { Text($0.lastPathComponent) }.accessibilityLabel("Voice samples").frame(minHeight: 120)
            HStack { Button("Add Audio Files...") { let p = NSOpenPanel(); p.allowsMultipleSelection = true; if p.runModal() == .OK { for url in p.urls where !samples.contains(url) { samples.append(url) } } }.accessibilityHint("Add recordings of the voice you have permission to clone."); Button("Clear Samples") { samples = [] }.accessibilityHint("Remove the selected sample list without deleting any files.") }
            Toggle("I have the rights and consent to clone this voice", isOn: $consent).accessibilityHint("Confirm that the speaker has given permission and you have the necessary rights.")
            Button("Create Voice") { model.clone(name: name, description: description, samples: samples, consent: consent) }.disabled(model.cloneCreated).accessibilityHint("Upload the samples and create a voice in your account.")
            }.disabled(model.busy)
            KeyboardTextView(text: .constant(model.cloneStatus), editable: false, accessibilityLabel: "Clone status", accessibilityHelp: "Upload progress and the result of creating the voice.", onTab: { NSApp.keyWindow?.selectNextKeyView(nil) }, onBackTab: { NSApp.keyWindow?.selectPreviousKeyView(nil) }, onReady: { _ in }).frame(height: 100)
            if model.cloneUploading { ProgressView().accessibilityLabel("Creating voice") }
        }
    }
    private var voiceSettings: some View {
        Form {
            if model.project.usesVoiceChangerV2 {
                VoiceConversionControls(settings: Binding(get: { model.project.conversion ?? VoiceConversion() }, set: { model.project.conversion = $0 }))
            }
            if model.project.modelId == "eleven_v3" || model.project.mode == .dialogue {
                Picker("Stability", selection: $model.project.stability) { Text("Creative, 0 percent").tag(0.0); Text("Natural, 50 percent").tag(0.5); Text("Robust, 100 percent").tag(1.0) }.accessibilityHint("Choose variation or consistency in delivery.")
            } else { field("Stability", value: $model.project.stability, hint: "Stability from zero to one.") }
            field("Similarity", value: $model.project.similarity, hint: "Voice similarity from zero to one.")
            if !model.project.modelId.hasPrefix("eleven_v4") {
                field("Speed", value: $model.project.speed, hint: "Speech speed from 0.25 to four, with one being normal speed.")
                if model.selectedModel?.data["can_use_style"] as? Bool == true { field("Style", value: $model.project.style, hint: "Style exaggeration from zero to one.") }
                if model.selectedModel?.data["can_use_speaker_boost"] as? Bool == true { Toggle("Speaker Boost", isOn: $model.project.speakerBoost).accessibilityHint("Enhance the similarity to the original speaker.") }
            }
        }
    }
    private func field(_ title: String, value: Binding<Double>, hint: String) -> some View { TextField(title, value: value, format: .number).accessibilityHint(hint) }
    private var dialogue: some View {
        VStack(alignment: .leading, spacing: 10) {
            List(lines, selection: $selectedLine) { Text($0.voiceName + ": " + $0.text.replacingOccurrences(of: "\n", with: " ")).tag($0.id) }.frame(minHeight: 140).accessibilityLabel("Dialogue lines").accessibilityHint("Choose a line to edit.")
            if let index = lines.firstIndex(where: { $0.id == selectedLine }) {
                Picker("Voice", selection: Binding(get: { lines[index].voiceId }, set: { id in lines[index].voiceId = id; lines[index].voiceName = model.voices.first { $0.id == id }?.name ?? id })) { ForEach(CatalogItem.preservingSelection(model.voices, id: lines[index].voiceId)) { Text($0.name).tag($0.id) } }.accessibilityHint("Voice for this dialogue line.")
                KeyboardTextView(text: $lines[index].text, editable: true, accessibilityLabel: "Dialogue text", accessibilityHelp: "Text spoken by this voice. Command+Shift+T inserts a speech tag.", maximumLength: 2000, onTab: { NSApp.keyWindow?.selectNextKeyView(nil) }, onBackTab: { NSApp.keyWindow?.selectPreviousKeyView(nil) }, onReady: { model.dialogueTextView = $0; updateTagLimit() }).frame(height: 160)
                Button("Insert Speech Tag...", action: model.insertSpeechTag).disabled(model.busy).accessibilityHint("Command+Shift+T. Insert before the cursor without replacing the selected passage.")
            }
            HStack {
                Button("Add Line") { let v = model.voices.first; let line = DialogueLine(voiceId: v?.id ?? "", voiceName: v?.name ?? ""); lines.append(line); selectedLine = line.id }.accessibilityHint("Add a new line of dialogue.")
                Button("Remove") { if let i = lines.firstIndex(where: { $0.id == selectedLine }) { lines.remove(at: i); selectedLine = lines.first?.id } }.accessibilityHint("Remove the selected dialogue line.")
                Button("Move Up") { move(-1) }.accessibilityHint("Move the selected line earlier.")
                Button("Move Down") { move(1) }.accessibilityHint("Move the selected line later.")
                Spacer(); Button("OK") { if lines.reduce(0, { $0 + $1.text.utf16.count }) > 2000 || Set(lines.map(\.voiceId)).count > 10 { model.showResult("Dialogue too long", "Use up to 2,000 characters and 10 voices.") } else { model.project.dialogue = lines; model.tool = nil } }.accessibilityHint("Save changes to the dialogue.")
            }
            Text("\(lines.reduce(0) { $0 + $1.text.utf16.count }) / 2,000 characters; up to 10 voices.")
        }
    }
    private func move(_ delta: Int) { guard let i = lines.firstIndex(where: { $0.id == selectedLine }), lines.indices.contains(i + delta) else { return }; lines.swapAt(i, i + delta) }
    private func updateTagLimit() { model.dialogueTagLimit = 2000 - lines.filter { $0.id != selectedLine }.reduce(0) { $0 + $1.text.utf16.count } }
}

private struct VoiceConversionControls: View {
    @Binding var settings: VoiceConversion

    private func bounded<T: Comparable>(_ value: Binding<T>, _ range: ClosedRange<T>) -> Binding<T> {
        Binding(get: { value.wrappedValue }, set: { if range.contains($0) { value.wrappedValue = $0 } })
    }

    var body: some View {
        Picker("Performance", selection: $settings.singing) {
            Text("Speech").tag(false)
            Text("Singing").tag(true)
        }.accessibilityHint("Singing preserves the original key. Use a clean solo vocal.")
        if settings.singing {
            TextField("Pitch shift in semitones", value: bounded($settings.pitch, -24...24), format: .number)
                .accessibilityHint("Enter minus 24 to plus 24, including decimals. Zero keeps the original key.")
        } else {
            Picker("Target accent", selection: $settings.accent) {
                ForEach(VoiceConversion.accents, id: \.self) { accent in
                    Text(accent.isEmpty ? "Target voice's own accent" : accent.replacingOccurrences(of: "_", with: " ").capitalized).tag(accent)
                }
            }.accessibilityHint("Raise accent strength above zero to hear this accent.")
            TextField("Accent strength, percent", value: bounded($settings.accentPercent, 0...100), format: .number)
                .accessibilityHint("Zero keeps the source accent. 100 applies the target accent fully.")
            TextField("Melody strength, percent", value: bounded($settings.melodyPercent, 0...100), format: .number)
                .accessibilityHint("Zero keeps the original intonation. 100 uses the target voice's intonation.")
            TextField("Cadence strength, percent", value: bounded($settings.cadencePercent, 0...100), format: .number)
                .accessibilityHint("Zero keeps the original timing. 100 follows the target voice's pace and pauses.")
        }
    }
}
