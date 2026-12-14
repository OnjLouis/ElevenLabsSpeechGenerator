using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace ElevenLabsSpeechGenerator
{
    internal sealed class VoiceConversion
    {
        internal const string Model = "eleven_voice_changer_v2";
        internal const int PitchLimit = 24;
        internal static readonly string[] Accents = { "", "american", "british", "australian", "canadian", "indian", "nigerian", "scottish", "south_african" };
        public bool Singing { get; set; }
        public double Pitch { get; set; }
        public string Accent { get; set; }
        public int AccentPercent { get; set; }
        public int MelodyPercent { get; set; }
        public int CadencePercent { get; set; }

        public VoiceConversion() { Accent = ""; }

        internal static List<NamedItem> Models(List<NamedItem> available)
        {
            var choices = new List<NamedItem>();
            var current = available.Find(x => x.Id == Model);
            choices.Add(current ?? new NamedItem { Id = Model, Name = "Voice Changer v2" });
            if (available.Count == 0)
            {
                choices.Add(new NamedItem { Id = "eleven_multilingual_sts_v2", Name = "Voice Changer v1 Multilingual (deprecated)" });
                choices.Add(new NamedItem { Id = "eleven_english_sts_v2", Name = "Voice Changer v1 English (deprecated)" });
            }
            foreach (var item in available)
            {
                if (item.Id == Model) continue;
                string name = item.Name;
                if (item.Id == "eleven_multilingual_sts_v2") name = "Voice Changer v1 Multilingual (deprecated)";
                if (item.Id == "eleven_english_sts_v2") name = "Voice Changer v1 English (deprecated)";
                choices.Add(new NamedItem { Id = item.Id, Name = name, Data = item.Data });
            }
            return choices;
        }

        internal void Validate()
        {
            if (double.IsNaN(Pitch) || Math.Abs(Pitch) > PitchLimit)
                throw new InvalidDataException("Pitch shift must be between minus 24 and plus 24 semitones.");
            if (Array.IndexOf(Accents, Accent) < 0) throw new InvalidDataException("Choose a supported target accent.");
            foreach (int percent in new[] { AccentPercent, MelodyPercent, CadencePercent })
                if (percent < 0 || percent > 100) throw new InvalidDataException("Voice Changer percentages must be between 0 and 100.");
        }

        internal void AddFields(Dictionary<string, string> fields)
        {
            Validate();
            fields["voice_changer_mode"] = Singing ? "singing" : "speech";
            if (Singing)
            {
                fields["pitch_shift_semitones"] = Pitch.ToString(CultureInfo.InvariantCulture);
                return;
            }
            if (AccentPercent > 0 && Accent.Length > 0) fields["target_accent"] = Accent;
            fields["accent_strength"] = (AccentPercent / 100m).ToString(CultureInfo.InvariantCulture);
            if (MelodyPercent > 0) fields["melody_strength"] = (MelodyPercent / 100m).ToString(CultureInfo.InvariantCulture);
            fields["cadence_strength"] = (CadencePercent / 100m).ToString(CultureInfo.InvariantCulture);
        }

        internal string Summary()
        {
            if (!Singing) return "Voice Changer v2, speech mode.";
            var shift = Pitch == 0 ? "original key" : (Pitch > 0 ? "plus " : "minus ") + Math.Abs(Pitch) + " semitones";
            return "Voice Changer v2, singing mode, " + shift + ".";
        }
    }
}
