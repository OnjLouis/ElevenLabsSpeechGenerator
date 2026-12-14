import XCTest
@testable import ElevenLabsSpeechGeneratorMac

final class VoiceConversionTests: XCTestCase {
    func testModelsAndOldProject() throws {
        let choices = VoiceConversion.models([])
        XCTAssertEqual(choices.first?.id, VoiceConversion.model)
        XCTAssertEqual(choices.count, 3)
        XCTAssertEqual(VoiceConversion.models(choices).map(\.id), choices.map(\.id))
        let old = CatalogItem(id: "eleven_multilingual_sts_v2", name: "Old", data: ["can_use_style": true])
        let models = VoiceConversion.models([old])
        XCTAssertTrue(models[1].name.contains("deprecated"))
        XCTAssertEqual(models[1].data["can_use_style"] as? Bool, true)
        var p = SpeechProject()
        p.mode = .voiceChanger
        p.modelId = old.id
        let encoded = try JSONEncoder().encode(p)
        XCTAssertFalse(String(decoding: encoded, as: UTF8.self).contains("Conversion"))
        var saved = try JSONDecoder().decode(SpeechProject.self, from: encoded)
        XCTAssertEqual(saved, p)
        saved.conversion = VoiceConversion(singing: true)
        XCTAssertTrue(try saved.conversionFields().isEmpty)
        saved.modelId = VoiceConversion.model
        saved.mode = .transcription
        XCTAssertTrue(try saved.conversionFields().isEmpty)
    }

    func testPerformanceFieldsAndPortableSettings() throws {
        var p = SpeechProject()
        p.mode = .voiceChanger
        p.modelId = VoiceConversion.model
        XCTAssertEqual(try p.conversionFields(), ["voice_changer_mode":"speech", "accent_strength":"0.0", "cadence_strength":"0.0"])
        let windows = #"{"Singing":true,"Pitch":-2.5,"Accent":"south_african","AccentPercent":65,"MelodyPercent":50,"CadencePercent":100}"#
        p.conversion = try JSONDecoder().decode(VoiceConversion.self, from: Data(windows.utf8))
        XCTAssertEqual(try p.conversionFields(), ["voice_changer_mode":"singing", "pitch_shift_semitones":"-2.5"])
        XCTAssertTrue(p.conversion!.summary.contains("minus"))
        p.conversion?.singing = false
        let saved = try JSONDecoder().decode(SpeechProject.self, from: JSONEncoder().encode(p))
        XCTAssertEqual(saved, p)
        XCTAssertEqual(try saved.conversionFields(), ["voice_changer_mode":"speech", "accent_strength":"0.65", "target_accent":"south_african", "melody_strength":"0.5", "cadence_strength":"1.0"])
    }

    func testRanges() throws {
        for pitch in [-24.0, 24.0] { try VoiceConversion(pitch: pitch).validate() }
        for invalid in [VoiceConversion(pitch: .nan), VoiceConversion(pitch: 24.01), VoiceConversion(pitch: -25), VoiceConversion(accent: "bad"), VoiceConversion(accentPercent: -1), VoiceConversion(melodyPercent: 101), VoiceConversion(cadencePercent: 101)] {
            var p = SpeechProject()
            p.conversion = invalid
            XCTAssertThrowsError(try p.validateStructure())
        }
    }
}
