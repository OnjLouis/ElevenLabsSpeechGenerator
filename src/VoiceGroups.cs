using System;
using System.Collections.Generic;
using System.IO;
namespace ElevenLabsSpeechGenerator
{
    internal static class VoiceGroups
    {
        // https://elevenlabs.io/docs/help-center/product/voices/my-voices/what-are-default-voices
        private static readonly HashSet<string> DefaultVoiceIds = new HashSet<string>(StringComparer.Ordinal)
        {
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
        };

        public static readonly string[] Names = { "All voices", "Your voices", "Cloned voices", "Designed voices", "Default voices", "Shared voices" };
        internal static string GenerationWarning(SpeechProject project, List<NamedItem> voices, DateTime today)
        {
            bool dialogue = project.Mode == SpeechMode.Dialogue;
            if (!dialogue && project.Mode != SpeechMode.TextToSpeech && project.Mode != SpeechMode.VoiceChanger && project.Mode != SpeechMode.VoiceRemix) return "";
            var action = dialogue ? "Use Edit Dialogue to change the voice on each affected line." : "Choose a replacement in Voice.";
            var retiring = new List<string>();
            for (int i = 0; i < (dialogue ? project.Dialogue.Count : 1); i++)
            {
                var id = dialogue ? project.Dialogue[i].VoiceId : project.VoiceId;
                var voice = voices.Find(item => item.Id == id);
                var label = dialogue ? "Line " + (i + 1) + " (" + project.Dialogue[i].VoiceName + ")" : "Selected voice";
                if (voice == null)
                    throw new InvalidDataException(label + " is missing from the voice list. Refresh voices and check your account. " + action);
                if (Matches(voice, "Default voices"))
                {
                    if (today.Date > new DateTime(2026, 12, 31))
                        throw new InvalidDataException(label + " uses a retired Default voice. " + action);
                    if (!retiring.Contains(voice.Name)) retiring.Add(voice.Name);
                }
            }
            if (retiring.Count == 0) return "";
            return "ElevenLabs will retire these voices after 31 December 2026. This project uses " + string.Join(", ", retiring.ToArray()) +
                ". " + action + " You can audition Infinity voices in the Voice Library. Continue to the generation confirmation?";
        }

        public static bool Matches(NamedItem voice, string group)
        {
            var category = JsonData.String(voice.Data, "category");
            bool isDefault = category == "premade" || DefaultVoiceIds.Contains(voice.Id);
            bool owner = JsonData.Bool(voice.Data, "is_owner");
            switch (group)
            {
                case "Your voices": return owner && !isDefault;
                case "Cloned voices": return !isDefault && (category == "cloned" || category == "professional");
                case "Designed voices": return !isDefault && category == "generated";
                case "Default voices": return isDefault;
                case "Shared voices": return voice.Data.ContainsKey("is_owner") && !owner && !isDefault;
                default: return true;
            }
        }
    }
}
