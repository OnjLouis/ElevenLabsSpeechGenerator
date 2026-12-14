import Foundation

struct VoiceConversion: Codable, Equatable {
    static let model = "eleven_voice_changer_v2"
    static let accents = ["", "american", "british", "australian", "canadian", "indian", "nigerian", "scottish", "south_african"]
    var singing = false
    var pitch = 0.0
    var accent = ""
    var accentPercent = 0
    var melodyPercent = 0
    var cadencePercent = 0

    enum CodingKeys: String, CodingKey {
        case singing = "Singing", pitch = "Pitch", accent = "Accent"
        case accentPercent = "AccentPercent", melodyPercent = "MelodyPercent", cadencePercent = "CadencePercent"
    }

    static func models(_ available: [CatalogItem]) -> [CatalogItem] {
        let legacy = [
            CatalogItem(id: "eleven_multilingual_sts_v2", name: "Voice Changer v1 Multilingual (deprecated)"),
            CatalogItem(id: "eleven_english_sts_v2", name: "Voice Changer v1 English (deprecated)")
        ]
        let current = available.first { $0.id == model } ?? CatalogItem(id: model, name: "Voice Changer v2")
        if available.isEmpty { return [current] + legacy }
        return [current] + available.filter { $0.id != model }.map { item in
            var choice = item
            if let old = legacy.first(where: { $0.id == item.id }) { choice.name = old.name }
            return choice
        }
    }

    func validate() throws {
        guard (-24...24).contains(pitch), pitch.isFinite else { throw SpeechError.validation("Pitch shift must be between minus 24 and plus 24 semitones.") }
        guard Self.accents.contains(accent) else { throw SpeechError.validation("Choose a supported target accent.") }
        guard [accentPercent, melodyPercent, cadencePercent].allSatisfy({ (0...100).contains($0) }) else {
            throw SpeechError.validation("Voice Changer percentages must be between 0 and 100.")
        }
    }

    var summary: String {
        guard singing else { return "Voice Changer v2, speech mode." }
        let shift = pitch == 0 ? "original key" : (pitch > 0 ? "plus " : "minus ") + abs(pitch).formatted() + " semitones"
        return "Voice Changer v2, singing mode, \(shift)."
    }
}

extension SpeechProject {
    var usesVoiceChangerV2: Bool { mode == .voiceChanger && modelId == VoiceConversion.model }

    func conversionFields() throws -> [String: String] {
        guard usesVoiceChangerV2 else { return [:] }
        let settings = conversion ?? VoiceConversion()
        try settings.validate()
        if settings.singing {
            return ["voice_changer_mode": "singing", "pitch_shift_semitones": String(settings.pitch)]
        }
        var fields = ["voice_changer_mode": "speech", "accent_strength": String(Double(settings.accentPercent) / 100),
                      "cadence_strength": String(Double(settings.cadencePercent) / 100)]
        if settings.accentPercent > 0 && !settings.accent.isEmpty { fields["target_accent"] = settings.accent }
        if settings.melodyPercent > 0 { fields["melody_strength"] = String(Double(settings.melodyPercent) / 100) }
        return fields
    }
}
