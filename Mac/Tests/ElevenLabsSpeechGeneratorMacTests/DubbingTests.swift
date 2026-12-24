import XCTest
@testable import ElevenLabsSpeechGeneratorMac

final class DubbingTests: XCTestCase {
    func testJobRoundTripAndResumeSafety() throws {
        var job = DubbingJob(); job.useUrl = true; job.sourceUrl = "https://example.invalid/source.mp3"; job.targetLanguage = "es"
        try job.validate(creating: true)
        XCTAssertEqual(try job.submissionFields()["model_id"], "dubbing_v2.5")
        job.projectId = "proj_test"; job.languageId = "lang_test"
        XCTAssertThrowsError(try job.validate(creating: true)); try job.validate(creating: false)
        XCTAssertThrowsError(try job.submissionFields())
        let saved = try JSONDecoder().decode(DubbingJob.self, from: SpeechFiles.json(job))
        XCTAssertEqual(saved.projectId, job.projectId); XCTAssertEqual(saved.targetLanguage, "es")
        XCTAssertFalse(DubbingJob.validId("../../escape")); XCTAssertFalse(DubbingJob.validId("project\n"))
    }
    func testDubbingOptionsAndLegacyJob() throws {
        var job = DubbingJob(); job.useUrl = true; job.sourceUrl = "https://example.invalid/test.mp3?x=1"
        let defaults = try job.submissionFields()
        XCTAssertNil(defaults["lipsync"]); XCTAssertNil(defaults["disable_voice_cloning"])
        job.libraryVoices = true
        XCTAssertEqual(try job.submissionFields()["disable_voice_cloning"], "true")
        job.syncVideo = true
        XCTAssertThrowsError(try job.submissionFields())
        job.sourceUrl = "https://example.invalid/test.mp4"
        XCTAssertEqual(try job.submissionFields()["lipsync"], "true")
        XCTAssertTrue(job.optionSummary.contains("charges extra"))
        job.projectId = "proj"
        let data = try SpeechFiles.json(job)
        let reopened = try JSONDecoder().decode(DubbingJob.self, from: data)
        XCTAssertTrue(reopened.syncVideo && reopened.libraryVoices)
        var old = try DubbingService.object(data)
        old.removeValue(forKey: "Lipsync"); old.removeValue(forKey: "DisableVoiceCloning")
        let legacy = try JSONDecoder().decode(DubbingJob.self, from: JSONSerialization.data(withJSONObject: old))
        XCTAssertFalse(legacy.syncVideo || legacy.libraryVoices)
    }
    func testIntegratedVideoStatus() throws {
        for state in ["pending", "processing"] {
            XCTAssertNil(try DubbingService.completedVideo(["lipsync": ["status": state, "stale": false]]))
        }
        XCTAssertThrowsError(try DubbingService.completedVideo([:]))
        for state in ["failed", "rejected", "unknown", "completed"] {
            XCTAssertThrowsError(try DubbingService.completedVideo(["lipsync": ["status": state, "stale": false, "synced_video": "http://example.invalid/v"]]))
        }
        XCTAssertThrowsError(try DubbingService.completedVideo(["lipsync": ["status": "completed", "stale": true, "synced_video": "https://example.invalid/v"]]))
    }
    func testStatusAndSecureDownloads() throws {
        XCTAssertNil(try DubbingService.completedAudio(["status": "queued"]))
        XCTAssertNil(try DubbingService.completedAudio(["status": "processing"]))
        XCTAssertEqual(try DubbingService.completedAudio(["status": "completed", "outputs": ["lossless_audio": "https://example.invalid/audio.wav"]])?.scheme, "https")
        for state in ["failed", "stale", "unknown"] { XCTAssertThrowsError(try DubbingService.completedAudio(["status": state])) }
        XCTAssertThrowsError(try DubbingService.completedAudio(["status": "completed", "outputs": ["lossless_audio": "http://example.invalid/audio.wav"]]))
        XCTAssertThrowsError(try DubbingService.completedAudio(["status": "completed", "outputs": ["lossless_audio": "https://user:password@example.invalid/audio.wav"]]))
    }
}
