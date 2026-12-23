import AppKit
import SwiftUI

struct LipsyncView: View {
    @ObservedObject var model: AppModel
    let back: () -> Void
    @State private var video = ""
    @State private var audio = ""
    @FocusState private var focus: Field?
    private enum Field { case video, audio, start }
    private var locked: Bool { model.busy || model.lipsyncJob != nil }

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text("Lipsync video").font(.headline)
            if model.lipsyncJob == nil {
                HStack {
                    TextField("Source video", text: $video).focused($focus, equals: .video)
                        .accessibilityHint("Local video up to 500 MB or public HTTPS URL. Up to 60 minutes at 1080p, or 15 minutes above 1080p up to 4K.")
                    Button("Browse Video...") { choose($video, field: .video) }
                        .accessibilityHint("Choose the original video. No upload until you confirm.")
                }.disabled(locked)
                HStack {
                    TextField("Replacement audio", text: $audio).focused($focus, equals: .audio)
                        .accessibilityHint("Optional dub, recording or public HTTPS URL. Must be no longer than the video. Leave blank for the original audio.")
                    Button("Browse Audio...") { choose($audio, field: .audio) }
                        .accessibilityHint("Select a replacement soundtrack up to 500 MB.")
                }.disabled(locked)
            }
            KeyboardTextView(text: $model.lipsyncStatus, editable: false, accessibilityLabel: "Lipsync status",
                accessibilityHelp: "Job ID, progress, expiry time when available, errors and saved MP4 path. Stop Waiting leaves accepted jobs on ElevenLabs.",
                onTab: { NSApp.keyWindow?.selectNextKeyView(nil) }, onBackTab: { NSApp.keyWindow?.selectPreviousKeyView(nil) },
                onReady: { _ in }).frame(minHeight: 120)
            HStack {
                Button(model.lipsyncJob == nil ? "Start Lipsync" : "Resume Lipsync") {
                    model.startLipsync(LipsyncInput(video: video, audio: audio))
                }.keyboardShortcut(.return, modifiers: .command).focused($focus, equals: .start)
                    .accessibilityHint("Command+Enter. Start asks before spending credits. Resume checks an existing job without another charge.")
                Button("Open Lipsync Job...", action: openJob)
                    .accessibilityHint("Select a saved Lipsync job to resume or download it again.")
                Button("New Lipsync") { prepare() }
                    .accessibilityHint("Prepare a separate job using the current dubbing sources when available. No jobs are deleted.")
                Button("Back to Dubbing", action: back).accessibilityHint("Return to Automatic Dubbing.")
            }.disabled(model.busy)
        }.onAppear {
            if model.lipsyncJob == nil { prepare() }
            else { focus = .start }
        }
    }

    private func choose(_ binding: Binding<String>, field: Field) {
        let panel = NSOpenPanel()
        if panel.runModal() == .OK, let url = panel.url { binding.wrappedValue = url.path }
        focus = field
    }

    private func prepare() {
        model.lipsyncJob = nil
        let dub = model.dubbingJob
        let source = dub.useUrl ? dub.sourceUrl : dub.inputFile
        let ext = (dub.useUrl ? URL(string: source)?.pathExtension : (source as NSString).pathExtension) ?? ""
        video = ["mp4", "mov", "mkv", "webm", "avi", "m4v"].contains(ext.lowercased()) ? source : ""
        audio = dub.outputFile
        model.lipsyncStatus = "Check the sources. Leave replacement audio blank to use the video's own audio. Lipsync spends credits separately from dubbing."
        DispatchQueue.main.async { focus = .video }
    }

    private func openJob() {
        let panel = NSOpenPanel()
        panel.directoryURL = LipsyncJob.folder
        panel.allowedContentTypes = [.json]
        guard panel.runModal() == .OK, let url = panel.url else { return }
        do {
            let job = try LipsyncJob.read(url)
            model.lipsyncJob = job
            model.lipsyncStatus = "Saved Lipsync job: \(job.id). Resume checks this job without submitting another."
            focus = .start
        } catch { model.showResult("Cannot open Lipsync job", error.localizedDescription) }
    }
}
