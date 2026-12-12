import XCTest
@testable import ElevenLabsSpeechGeneratorMac

final class VoiceRetirementTests: XCTestCase {
    func testDanielWithoutPremadeCategory() throws {
        let cutoff = try XCTUnwrap(ISO8601DateFormatter().date(from: "2027-01-01T00:00:00Z"))
        let before = cutoff.addingTimeInterval(-1)
        var daniel = CatalogItem(id: "onwK4e9ZLuTAKqWW03F9", name: "Daniel", data: ["category": "professional"])
        var p = SpeechProject()
        p.mode = .textToSpeech
        p.voiceId = daniel.id
        XCTAssertTrue(try VoiceGroups.generationWarning(p, voices: [daniel], now: before).contains("Daniel"))
        XCTAssertTrue(VoiceGroups.matches(daniel, group: "Default voices"))
        daniel.data.removeAll()
        p.mode = .dialogue
        p.dialogue = [DialogueLine(voiceId: daniel.id, voiceName: daniel.name)]
        XCTAssertTrue(try VoiceGroups.generationWarning(p, voices: [daniel], now: before).contains("Daniel"))
        XCTAssertThrowsError(try VoiceGroups.generationWarning(p, voices: [daniel], now: cutoff))
        daniel.id = "different"
        p.dialogue[0].voiceId = daniel.id
        XCTAssertTrue(try VoiceGroups.generationWarning(p, voices: [daniel], now: before).isEmpty)
    }

    func testReplacement() throws {
        let cutoff = try XCTUnwrap(ISO8601DateFormatter().date(from: "2027-01-01T00:00:00Z"))
        let before = cutoff.addingTimeInterval(-1)
        let voices = [CatalogItem(id: "old", name: "Original", data: ["category": "premade"]),
                      CatalogItem(id: "new", name: "Replacement", data: ["category": "professional"])]
        var p = SpeechProject()
        p.voiceId = "old"
        for mode in [SpeechMode.textToSpeech, .voiceChanger, .voiceRemix] {
            p.mode = mode
            XCTAssertTrue(try VoiceGroups.generationWarning(p, voices: voices, now: before).contains("Original"))
            XCTAssertThrowsError(try VoiceGroups.generationWarning(p, voices: voices, now: cutoff))
            XCTAssertEqual(p.voiceId, "old")
        }
        p.mode = .dialogue
        p.dialogue = [DialogueLine(voiceId: "new"), DialogueLine(voiceId: "old", voiceName: "Original")]
        XCTAssertTrue(try VoiceGroups.generationWarning(p, voices: voices, now: before).contains("Edit Dialogue"))
        XCTAssertThrowsError(try VoiceGroups.generationWarning(p, voices: [voices[1]], now: before)) {
            XCTAssertTrue($0.localizedDescription.contains("Line 2"))
        }
        XCTAssertEqual(p.dialogue[1].voiceId, "old")
        p.dialogue[1].voiceId = "new"
        XCTAssertTrue(try VoiceGroups.generationWarning(p, voices: voices, now: cutoff).isEmpty)
        p.mode = .transcription
        XCTAssertTrue(try VoiceGroups.generationWarning(p, voices: [], now: cutoff).isEmpty)
    }
}
