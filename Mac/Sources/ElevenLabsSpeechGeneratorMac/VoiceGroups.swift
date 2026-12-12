import Foundation

enum VoiceGroups {
    // https://elevenlabs.io/docs/help-center/product/voices/my-voices/what-are-default-voices
    private static let defaultVoiceIDs: Set<String> = [
        "CwhRBWXzGAHq8TQ4Fs17", // Roger
        "EXAVITQu4vr4xnSDxMaL", // Sarah
        "FGY2WhTYpPnrIDTdsKH5", // Laura
        "IKne3meq5aSn9XLyUdCD", // Charlie
        "JBFqnCBsd6RMkjVDRZzb", // George
        "N2lVS1w4EtoT3dr4eOWO", // Callum
        "SAz9YHcvj6GT2YYXdXww", // River
        "SOYHLrjzK2X1ezoPC6cr", // Harry
        "TX3LPaxmHKxFdv7VOQHJ", // Liam
        "Xb7hH8MSUJpSbSDYk0k2", // Alice
        "XrExE9yKIg1WjnnlVkGX", // Matilda
        "bIHbv24MWmeRgasZH58o", // Will
        "cgSgspJ2msm6clMCkdW9", // Jessica
        "cjVigY5qzO86Huf0OWal", // Eric
        "iP95p4xoKVk53GoZ742B", // Chris
        "nPczCjzI2devNBz1zQrb", // Brian
        "onwK4e9ZLuTAKqWW03F9", // Daniel
        "pFZP5JQG7iQjIQuC4Bku", // Lily
        "pqHfZKP75CvOlQylNhV4", // Bill
    ]

    static let names = ["All voices", "Your voices", "Cloned voices", "Designed voices", "Default voices", "Shared voices"]
    static func generationWarning(_ project: SpeechProject, voices: [CatalogItem], now: Date = Date()) throws -> String {
        let dialogue = project.mode == .dialogue
        guard dialogue || project.mode.needsVoice else { return "" }
        let action = dialogue ? "Use Edit Dialogue to change the voice on each affected line." : "Choose a replacement in Voice."
        let ids = dialogue ? project.dialogue.map(\.voiceId) : [project.voiceId]
        let retirement = DateComponents(calendar: Calendar(identifier: .gregorian), timeZone: TimeZone(secondsFromGMT: 0), year: 2027, month: 1, day: 1).date!
        var retiring: [String] = []
        for (i, id) in ids.enumerated() {
            let label = dialogue ? "Line \(i + 1) (\(project.dialogue[i].voiceName))" : "Selected voice"
            guard let voice = voices.first(where: { $0.id == id }) else {
                throw SpeechError.validation("\(label) is missing from the voice list. Refresh voices and check your account. \(action)")
            }
            guard matches(voice, group: "Default voices") else { continue }
            guard now < retirement else { throw SpeechError.validation("\(label) uses a retired Default voice. \(action)") }
            if !retiring.contains(voice.name) { retiring.append(voice.name) }
        }
        guard !retiring.isEmpty else { return "" }
        return "ElevenLabs will retire these voices after 31 December 2026. This project uses \(retiring.joined(separator: ", ")). \(action) You can audition Infinity voices in the Voice Library. Continue to the generation confirmation?"
    }

    static func matches(_ voice: CatalogItem, group: String) -> Bool {
        let category = voice.string("category")
        let isDefault = category == "premade" || defaultVoiceIDs.contains(voice.id)
        let owner = voice.data["is_owner"] as? Bool
        switch group {
        case "Your voices": return owner == true && !isDefault
        case "Cloned voices": return !isDefault && (category == "cloned" || category == "professional")
        case "Designed voices": return !isDefault && category == "generated"
        case "Default voices": return isDefault
        case "Shared voices": return owner == false && !isDefault
        default: return true
        }
    }
    static func choices(_ voices: [CatalogItem], group: String, selected: String) -> [CatalogItem] {
        var filtered = voices.filter { matches($0, group: group) }
        if let current = voices.first(where: { $0.id == selected }), !filtered.contains(where: { $0.id == selected }) {
            filtered.append(CatalogItem(id: current.id, name: current.name + " (current, outside group)", data: current.data))
        }
        return CatalogItem.preservingSelection(filtered, id: selected)
    }
}
