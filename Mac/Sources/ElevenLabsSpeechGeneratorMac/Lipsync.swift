import Foundation

struct LipsyncInput {
    var video = ""
    var audio = ""

    init(video: String = "", audio: String = "") {
        self.video = video.trimmingCharacters(in: .whitespacesAndNewlines)
        self.audio = audio.trimmingCharacters(in: .whitespacesAndNewlines)
    }

    func parts() throws -> (fields: [String: String], files: [(String, URL)]) {
        var fields = ["model_id": "eleven_lipsync_v1"]
        var files: [(String, URL)] = []
        for (name, value) in [("video", video), ("audio", audio)] {
            if name == "audio" && value.isEmpty { continue }
            if value.hasPrefix("/") {
                let url = URL(fileURLWithPath: value)
                let attrs = try url.resourceValues(forKeys: [.fileSizeKey, .isRegularFileKey])
                guard attrs.isRegularFile == true, let size = attrs.fileSize, size > 0, size <= 500 * 1024 * 1024 else {
                    throw SpeechError.validation("Choose a nonempty \(name) file up to 500 MB.")
                }
                files.append((name + "_file", url))
            } else {
                guard let url = URL(string: value), url.scheme == "https", let host = url.host, !host.isEmpty,
                      url.user == nil, url.password == nil else {
                    throw SpeechError.validation("Choose a local \(name) file or enter a public HTTPS URL without a username or password.")
                }
                fields[name + "_url"] = value
            }
        }
        return (fields, files)
    }

    func submit(_ api: SpeechService) async throws -> LipsyncJob {
        let input = try parts()
        let response = try await api.upload("/v1/lipsync", fields: input.fields, files: input.files)
        let data = try DubbingService.object(response.data)
        guard let id = data["lipsync_id"] as? String, DubbingJob.validId(id) else {
            throw SpeechError.response("ElevenLabs did not return a usable Lipsync job ID.")
        }
        return LipsyncJob(id: id)
    }
}

struct LipsyncJob: Codable {
    let id: String
    enum CodingKeys: String, CodingKey { case id = "Id" }
    static var folder: URL { DraftStore.folder.appendingPathComponent("Lipsync jobs") }

    private func validate() throws {
        guard DubbingJob.validId(id) else { throw SpeechError.validation("Invalid Lipsync job ID.") }
    }

    func save(to folder: URL = Self.folder) throws {
        try validate()
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        let data = try SpeechFiles.json(self)
        for name in [id, "Last"] {
            try data.write(to: folder.appendingPathComponent(name + ".lipsync.json"), options: .atomic)
        }
    }

    static func read(_ url: URL) throws -> Self {
        guard (try url.resourceValues(forKeys: [.fileSizeKey]).fileSize ?? 0) <= 4096 else {
            throw SpeechError.validation("The Lipsync job file is too large.")
        }
        let job = try JSONDecoder().decode(Self.self, from: Data(contentsOf: url))
        try job.validate()
        return job
    }

    func check(_ api: SpeechService) async throws -> (state: String, url: URL?) {
        try validate()
        let data = try DubbingService.object(await api.get("/v1/lipsync/" + id))
        return try Self.result(data)
    }

    static func result(_ data: [String: Any]) throws -> (state: String, url: URL?) {
        let state = data["status"] as? String ?? ""
        switch state {
        case "preparing", "queued", "processing": return (state, nil)
        case "failed", "rejected":
            let error = data["error"] as? [String: Any]
            let detail = error?["message"] as? String ?? data["error"] as? String ?? "Check the video, audio and duration limits."
            throw SpeechError.response("Lipsync \(state). \(detail)")
        case "completed":
            guard let path = (data["outputs"] as? [String: Any])?["synced_video"] as? String,
                  let url = URL(string: path), url.scheme == "https", let host = url.host, !host.isEmpty,
                  url.user == nil, url.password == nil else {
                throw SpeechError.response("The job did not provide a secure video download.")
            }
            if let expiry = data["expires_at"] as? String {
                let formatter = ISO8601DateFormatter()
                if expiry.contains(".") { formatter.formatOptions.insert(.withFractionalSeconds) }
                if let date = formatter.date(from: expiry) {
                    return (state + ". This job expires " + date.formatted(date: .long, time: .shortened) + " local time.", url)
                }
            }
            return (state, url)
        default: throw SpeechError.response("Unrecognised Lipsync status.")
        }
    }

    @MainActor func wait(_ api: SpeechService, folder: URL, progress: (String) -> Void) async throws -> URL {
        let start = Date()
        var previous = ""
        while Date().timeIntervalSince(start) < 7200 {
            try Task.checkCancellation()
            let result = try await check(api)
            if result.state != previous { progress(result.state); previous = result.state }
            if let url = result.url {
                let output = SpeechFiles.next(folder: folder, stem: "Lipsync " + id, ext: ".mp4")
                return try await DubbingDownload().receive(url, output: output)
            }
            try await Task.sleep(for: .seconds(5))
        }
        throw SpeechError.response("Stopped waiting after two hours. Resume this Lipsync job later.")
    }
}
