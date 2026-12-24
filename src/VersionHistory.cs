using System;
using System.Drawing;
using System.Windows.Forms;

namespace ElevenLabsSpeechGenerator
{
    internal static class VersionHistory
    {
        internal static readonly string Text = AppVersion.Short + Environment.NewLine + Environment.NewLine +
            "Automatic Dubbing can now save a lip-synced video alongside the audio. You can also use library voices instead of cloning speakers. Both options start off. Lipsync costs extra." + Environment.NewLine + Environment.NewLine +
            "1.5.1" + Environment.NewLine + Environment.NewLine +
            "Dialogue now reports credits used, including custom voice charges. Voice Library explains when your workspace blocks a voice. Automatic Dubbing explains source length and music checks. Lipsync shows when a completed job expires." + Environment.NewLine + Environment.NewLine +
            "1.5.0" + Environment.NewLine + Environment.NewLine +
            "Automatic Dubbing now includes Lipsync. Match the people speaking in a video to a finished dub, another recording or the original soundtrack. Save the result as an MP4. Lipsync uses additional credits." + Environment.NewLine + Environment.NewLine +
            "1.4.1" + Environment.NewLine + Environment.NewLine +
            "New dubbing jobs use Dubbing v2.5. New Voice Design and Voice Remix projects use v4. Saved projects keep their model. Voice Changer explains when ElevenLabs detects copyrighted material in a recording." + Environment.NewLine + Environment.NewLine +
            "1.4.0" + Environment.NewLine + Environment.NewLine +
            "Voice Changer v2 converts speech and singing. Shift the key for singing or adjust accent, melody and cadence for speech. Saved projects keep their selected model." + Environment.NewLine + Environment.NewLine +
            "1.3.2" + Environment.NewLine + Environment.NewLine +
            "Generation warns about Default voices through 31 December 2026. Missing or retired voices stop generation before credits are spent, including in dialogue." + Environment.NewLine + Environment.NewLine +
            "1.3.1" + Environment.NewLine + Environment.NewLine +
            "Ctrl+Backspace deletes the previous word or the selected text in editable fields." + Environment.NewLine + Environment.NewLine +
            "1.3.0" + Environment.NewLine + Environment.NewLine +
            "Added Scribe v3 with number formatting and secondary languages. New transcription drafts use v3; existing projects keep their saved model. Voice Changer uses the supported ElevenLabs endpoint. Credit Balance shows the percentage remaining and lists active overage billing and any reported charge after the reset. Status log shows the reported credits used for a text-to-speech run, including newly generated parts." + Environment.NewLine + Environment.NewLine +
            "1.2.3" + Environment.NewLine + Environment.NewLine +
            "Copy Voice ID in Voice Library copies the selected voice ID with Ctrl+Shift+C. The ID is also listed in Details." + Environment.NewLine + Environment.NewLine +
            "1.2.2" + Environment.NewLine + Environment.NewLine +
            "Generation History now displays voice names and full transcripts for current speech and dialogue recordings. Search includes the full transcript on the current page. History playback and downloads retrieve playable WAV files, including recordings originally generated as raw PCM. Windows playback errors appear above the active dialog." + Environment.NewLine + Environment.NewLine +
            "1.2.1" + Environment.NewLine + Environment.NewLine +
            "Generation History, Voice Library and pronunciation dictionaries now offer Previous Page as well as Next Page. Navigation remains usable after failed requests; Refresh returns to the first page." + Environment.NewLine + Environment.NewLine +
            "1.2.0" + Environment.NewLine +
            "" + Environment.NewLine +
            "- Voice Library can automatically preview selected voices; Enter or Preview / Stop toggles playback." + Environment.NewLine +
            "- Rename voices owned by your account without changing their IDs or recordings." + Environment.NewLine +
            "- Expanded the speech-tag picker with current official examples." + Environment.NewLine +
            "- Voice dropdowns and the speech-tag list now accept multi-letter typing navigation." + Environment.NewLine +
            "" + Environment.NewLine +
            "1.1.1" + Environment.NewLine +
            "" + Environment.NewLine +
            "Version History is now available from the Help menu, including when offline.";

        internal static ApiKeyTestResultForm CreateDialog()
        {
            return new ApiKeyTestResultForm(Text, "Version history") { Size = new Size(720, 480) };
        }

        internal static void Show(IWin32Window owner)
        {
            using (var dialog = CreateDialog()) dialog.ShowDialog(owner);
        }
    }
}
