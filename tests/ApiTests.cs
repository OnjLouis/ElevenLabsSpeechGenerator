using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;

namespace ElevenLabsSpeechGenerator
{
    internal static class ApiTests
    {
        private static int checks;
        private static void Check(bool value, string message) { if (!value) throw new Exception(message); checks++; }
        private static void TestSubscriptionBalance()
        {
            {
                var text = SubscriptionBalance.Parse("{\"character_count\":37,\"character_limit\":100,\"max_credit_limit_extension\":0}").Format(DateTimeOffset.UtcNow);
                Check(text.Contains("(63%)") && !text.Contains("Overage billing:"), "Disabled overages must not add a status line.");
            }
            {
                var text = SubscriptionBalance.Parse("{\"character_count\":37,\"character_limit\":100,\"max_credit_limit_extension\":25,\"can_extend_character_limit\":false,\"current_overage\":{\"amount\":\"0.00\",\"currency\":\"usd\"}}").Format(DateTimeOffset.UtcNow);
                Check(text.Contains("Next reset: unavailable." + Environment.NewLine + "Overage billing: on.") && !text.Contains("Current overage charge"), "Enabled overages must appear after the reset, without a zero charge.");
            }
            {
                var text = SubscriptionBalance.Parse("{\"character_count\":0,\"character_limit\":0,\"can_extend_character_limit\":true}").Format(DateTimeOffset.UtcNow);
                Check(!text.Contains("%") && !text.Contains("Overage billing:"), "Credit balance percentage or overage details changed.");
            }
            {
                var text = SubscriptionBalance.Parse("{\"character_count\":1,\"character_limit\":100000,\"max_credit_limit_extension\":\"unlimited\",\"current_overage\":{\"amount\":\"39.11\",\"currency\":\"usd\"}}").Format(DateTimeOffset.UtcNow);
                Check(text.Contains("(99%)") && text.Contains("Overage billing: on.") && text.Contains("Current overage charge: USD "), "Credit balance percentage or overage details changed.");
            }
            {
                var text = SubscriptionBalance.Parse("{\"character_count\":101,\"character_limit\":100,\"max_credit_limit_extension\":\"invalid\",\"current_overage\":{\"amount\":\"39.11\"}}").Format(DateTimeOffset.UtcNow);
                Check(text.Contains("(0%)") && text.Contains("exceeded by") && !text.Contains("Overage billing:") && !text.Contains("Current overage charge"), "Credit balance percentage or overage details changed.");
            }
            {
                var text = SubscriptionBalance.Parse("{\"character_count\":20,\"character_limit\":100,\"max_credit_limit_extension\":0,\"current_overage\":{\"amount\":\"1.25\",\"currency\":\"usd\"}}").Format(DateTimeOffset.UtcNow);
                Check(!text.Contains("Overage billing:") && text.Contains("Next reset: unavailable." + Environment.NewLine + "Current overage charge: USD "), "An existing charge must still be reported after overages are disabled.");
            }
        }

        private static void TestRunCreditUsage()
        {
            var five = RunCreditUsage.Parse("5");
            var seven = RunCreditUsage.Parse("7");
            Check(five == 5m && seven == 7m && RunCreditUsage.Parse("1.25") == 1.25m && RunCreditUsage.Parse("0") == 0m,
                "Valid response costs should be kept exactly.");
            foreach (var invalid in new[] { null, "", "-2", "1,2", "4.2x", "4e2", "1.", "2\r\n1" })
                Check(RunCreditUsage.Parse(invalid) == null, "Missing or invalid costs must not appear as charges.");
            Check(RunCreditUsage.CompletionLine(new[] { five, seven }) == "Credits used this run: 12.", "Confirmed requests must be summed.");
            Check(RunCreditUsage.CompletionLine(new[] { five, (decimal?)null }) == null &&
                RunCreditUsage.CompletionLine(new decimal?[0]) == null, "An incomplete or empty run must not display a total.");
        }

        public static int Run()
        {
            ServicePointManager.Expect100Continue = false;
            TestCatalogPages();
            TestHistoryMetadata();
            TestHistoryPlayback();
            TestSubscriptionBalance();
            TestRunCreditUsage();
            Check(SpeechClient.ExtractErrorMessage("{\"detail\":{\"code\":\"source_too_short\"}}").Contains("half a second"), "Explain minimum dubbing length");
            string failedState;
            foreach (var code in new[] { "source_too_short", "copyrighted_material_detected" })
            {
                try
                {
                    DubbingService.CompletedAudio("{\"status\":\"failed\",\"error\":{\"code\":\"" + code + "\",\"message\":\"Rejected\"}}", out failedState);
                    throw new Exception("Failed dub accepted");
                }
                catch (InvalidDataException ex)
                {
                    Check(ex.Message.Contains(code == "source_too_short" ? "half a second" : "copyrighted material"), "Explain failed dubbing checks");
                }
            }
            var folder = Path.Combine(AppPaths.AppFolder, "ApiFixtures"); Directory.CreateDirectory(folder);
            var p = new SpeechProject { VoiceId = "voice-a", Text = "Hello" };
            var shared = new NamedItem { Data = new Dictionary<string, object> { { "add_blocked_reason", "custom_rates_disabled_by_workspace" } } };
            Check(shared.AddBlockedReason.Contains("custom rate"), "Explain blocked shared voices");
            shared.Data["add_blocked_reason"] = null;
            Check(shared.AddBlockedReason == "", "Allow adding voices without a restriction");
            shared.Data.Clear();
            Check(shared.AddBlockedReason == "", "Support older voice responses");
            var renameVoice = new NamedItem { Id = "owned", Name = "Original", Data = new Dictionary<string, object> { { "is_owner", true }, { "category", "cloned" } } };
            Serve(c => VoiceNames.Rename(c, renameVoice, "Renamed", CancellationToken.None), "application/json", Encoding.UTF8.GetBytes("{\"status\":\"ok\"}"), (request, body) => {
                Check(request.StartsWith("POST /v1/voices/owned/edit ") && request.Contains("multipart/form-data"), "Rename must use the edit endpoint and multipart form.");
                Check(body.Contains("name=\"name\"") && body.Contains("Renamed") && !body.Contains("filename=") && !body.Contains("description") && !body.Contains("labels"), "Rename must not replace samples or metadata.");
            });
            Check(renameVoice.Name == "Original", "The API operation must leave local metadata untouched until its caller confirms success.");
            Serve(c => { bool renameRejected = false; try { VoiceNames.Rename(c, renameVoice, "Renamed", CancellationToken.None); } catch (InvalidDataException) { renameRejected = true; } Check(renameRejected, "An unconfirmed rename must be rejected."); }, "application/json", Encoding.UTF8.GetBytes("{\"status\":\"unexpected\"}"), null);
            var clip = Path.Combine(folder, "clip.mp4"); File.WriteAllText(clip, "test video");
            var lips = new LipsyncInput(clip, "https://example.invalid/dub.wav");
            LipsyncJob synced = null;
            Serve(c => synced = lips.Submit(c, CancellationToken.None), "application/json", Encoding.UTF8.GetBytes("{\"lipsync_id\":\"lipsync_test\",\"status\":\"preparing\"}"), (request, body) => {
                Check(request.StartsWith("POST /v1/lipsync ") && body.Contains("name=\"video_file\"") && body.Contains("test video"), "Lipsync video upload");
                Check(body.Contains("name=\"audio_url\"") && body.Contains("eleven_lipsync_v1") && !body.Contains("target_language"), "Lipsync replacement audio and model");
            });
            synced.Save(folder);
            var savedLips = LipsyncJob.Read(Path.Combine(folder, "Last.lipsync.json"));
            Check(savedLips.Id == "lipsync_test" && !File.ReadAllText(Path.Combine(folder, "Last.lipsync.json")).Contains("https"), "Save only Lipsync job identity");
            string lipState = "";
            Serve(c => Check(savedLips.Check(c, CancellationToken.None, out lipState).AbsolutePath == "/out.mp4", "Lipsync output"), "application/json", Encoding.UTF8.GetBytes("{\"status\":\"completed\",\"expires_at\":\"2027-01-15T10:30:00.123+01:00\",\"outputs\":{\"synced_video\":\"https://example.invalid/out.mp4\"}}"), (request, body) => Check(request.StartsWith("GET /v1/lipsync/lipsync_test "), "Resume must not resubmit"));
            Check(lipState.Contains("expires") && lipState.Contains(new DateTime(2027, 1, 15, 9, 30, 0, DateTimeKind.Utc).ToLocalTime().ToString("f")), "Show local Lipsync expiry");
            foreach (var expiry in new[] { "null", "\"invalid\"", "\"2027-01-15\"" })
            {
                var json = "{\"status\":\"completed\",\"expires_at\":" + expiry + ",\"outputs\":{\"synced_video\":\"https://example.invalid/out.mp4\"}}";
                Check(LipsyncJob.Result(json, out lipState) != null && lipState == "completed", "Do not guess unavailable expiry");
            }
            Serve(c => {
                try { savedLips.Check(c, CancellationToken.None, out lipState); throw new Exception("Missing job accepted"); }
                catch (InvalidDataException ex) { Check(ex.Message.Contains("48 hours"), "Explain missing job without resubmitting"); }
            }, "application/json", Encoding.UTF8.GetBytes("{}"), (request, body) => Check(request.StartsWith("GET "), "Lookup only"), 404);
            foreach (var pending in new[] { "preparing", "queued", "processing" })
                Check(LipsyncJob.Result("{\"status\":\"" + pending + "\"}", out lipState) == null, "Pending Lipsync state");
            foreach (var invalid in new[] { "failed", "rejected", "unknown", "completed" }) {
                bool refused = false;
                try { LipsyncJob.Result("{\"status\":\"" + invalid + "\",\"outputs\":{\"synced_video\":\"http://example.invalid/v\"}}", out lipState); }
                catch (InvalidDataException) { refused = true; }
                Check(refused, "Refuse invalid Lipsync status or download");
            }
            foreach (var bad in new[] { "http://example.invalid/v", "https://user:pass@example.invalid/v", "" }) {
                bool refused = false; try { new LipsyncInput(bad, ""); } catch (InvalidDataException) { refused = true; }
                Check(refused, "Refuse unsafe Lipsync source");
            }
            Check(DubbingService.MediaExtension(Encoding.ASCII.GetBytes("0000ftypisom"), true) == ".mp4", "Lipsync MP4 header");
            bool badVideo = false; try { DubbingService.MediaExtension(Encoding.ASCII.GetBytes("not a video!"), true); } catch (InvalidDataException) { badVideo = true; }
            Check(badVideo, "Reject invalid MP4 header");
            var dub = new DubbingJob { UseUrl = true, SourceUrl = "https://example.invalid/source.mp3", TargetLanguage = "es", Name = "Test dub" };
            Serve(c => new DubbingService(c).Create(dub, CancellationToken.None), "application/json", Encoding.UTF8.GetBytes("{\"project_id\":\"proj_test\",\"language_ids\":[\"lang_test\"],\"status\":\"queued\"}"), (request, body) =>
            {
                Check(!body.Contains("lipsync") && !body.Contains("disable_voice_cloning"), "Optional dubbing fields must be omitted by default");
                Check(request.StartsWith("POST /v1/dubbing/project "), "Dubbing must use the current project API.");
                Check(body.Contains("name=\"model_id\"\r\n\r\ndubbing_v2.5\r\n") && body.Contains("target_language") && body.Contains("source_url") && !body.Contains("name=\"file\"") && !body.Contains("source_language"), "Dubbing URL or automatic-language payload changed.");
            });
            Check(dub.ProjectId == "proj_test" && dub.LanguageId == "lang_test", "Dubbing IDs must be retained for safe resume.");
            dub.Save(folder); var reopened = DubbingJob.Read(Path.Combine(folder, "proj_test.dubbing.json"));
            Check(reopened.ProjectId == dub.ProjectId && reopened.TargetLanguage == "es", "Dubbing jobs must round trip.");
            bool resubmitted = false;
            try { reopened.Validate(true); resubmitted = true; } catch (InvalidDataException) { }
            Check(!resubmitted, "Existing dubbing jobs must not be resubmitted.");
            var legacy = JsonData.Serializer().Deserialize<DubbingJob>("{\"ProjectId\":\"old\"}");
            legacy.Validate(false);
            Check(!legacy.Lipsync && !legacy.DisableVoiceCloning, "Old jobs must keep their defaults");
            var integrated = new DubbingJob { UseUrl = true, SourceUrl = "https://example.invalid/source.MP3?a=1", DisableVoiceCloning = true };
            integrated.Validate(true);
            integrated.Lipsync = true;
            bool audioRejected = false;
            try { integrated.Validate(true); } catch (InvalidDataException) { audioRejected = true; }
            Check(audioRejected && integrated.OptionSummary().Contains("charges extra"), "Lipsync requires video and an explicit charge warning");
            integrated.SourceUrl = "https://example.invalid/source.mp4";
            Serve(c => new DubbingService(c).Create(integrated, CancellationToken.None), "application/json", Encoding.UTF8.GetBytes("{\"project_id\":\"video_test\"}"), (request, body) =>
            {
                Check(request.StartsWith("POST /v1/dubbing/project "), "Integrated dubbing endpoint changed");
                foreach (var field in new[] { "lipsync", "disable_voice_cloning" })
                    Check(body.Contains("name=\"" + field + "\"\r\n\r\ntrue\r\n"), "Missing dubbing option " + field);
            });
            integrated.Save(folder);
            var savedJob = DubbingJob.Read(Path.Combine(folder, "video_test.dubbing.json"));
            Check(savedJob.Lipsync && savedJob.DisableVoiceCloning, "Integrated dubbing options must round trip");
            foreach (var state in new[] { "pending", "processing" })
                Check(DubbingService.CompletedVideo("{\"lipsync\":{\"status\":\"" + state + "\",\"stale\":false}}") == null, "Lipsync still pending");
            const string videoJson = "{\"lipsync\":{\"status\":\"completed\",\"stale\":false,\"synced_video\":\"https://example.invalid/out\"}}";
            Check(DubbingService.CompletedVideo(videoJson).Scheme == "https", "Missing integrated video");
            foreach (var invalidVideo in new[] { "{}", videoJson.Replace("false", "true"), videoJson.Replace("https:", "http:"), videoJson.Replace("completed", "rejected"), videoJson.Replace("completed", "failed"), videoJson.Replace("completed", "unknown"), videoJson.Replace("synced_video", "missing") })
            {
                bool refused = false;
                try { DubbingService.CompletedVideo(invalidVideo); } catch (InvalidDataException) { refused = true; }
                Check(refused, "Unsafe or outdated video accepted");
            }
            string dubState;
            Check(DubbingService.CompletedAudio("{\"status\":\"queued\"}", out dubState) == null && dubState == "queued", "Queued dubbing must remain pending.");
            Check(DubbingService.CompletedAudio("{\"status\":\"completed\",\"outputs\":{\"lossless_audio\":\"https://example.invalid/audio.wav\"}}", out dubState).Scheme == "https", "Completed dubbing output not recognised.");
            foreach (var invalid in new[] { "{\"status\":\"stale\"}", "{\"status\":\"failed\",\"error\":{\"message\":\"fixture failure\"}}", "{\"status\":\"completed\",\"outputs\":{\"lossless_audio\":\"http://example.invalid/audio.wav\"}}", "{\"status\":\"unknown\"}" })
            {
                bool accepted = false; try { DubbingService.CompletedAudio(invalid, out dubState); accepted = true; } catch (InvalidDataException) { }
                Check(!accepted, "Dubbing must reject stale, failed, insecure or unknown responses.");
            }
            Check(!DubbingJob.ValidId("../../escape") && !DubbingJob.ValidId("project\n") && DubbingJob.ValidId("proj_123-abc"), "Dubbing job IDs must not escape paths.");
            Check(DubbingService.LosslessExtension(Encoding.ASCII.GetBytes("fLaCfixture!")) == ".flac", "Dubbing FLAC must not be mislabeled as WAV");
            bool invalidAudio = false; try { DubbingService.LosslessExtension(Encoding.ASCII.GetBytes("not an audio")); } catch (InvalidDataException) { invalidAudio = true; } Check(invalidAudio, "Unknown dubbing audio must be rejected");
            var path = Path.Combine(folder, "speech.mp3");
            Serve(c => Check(c.Generate(p, null, path, CancellationToken.None).ReportedCredits == 21m, "Speech cost header was lost."), "audio/mpeg", Encoding.ASCII.GetBytes("ID3fixture"), (request, body) =>
            {
                Check(request.StartsWith("POST /v1/text-to-speech/voice-a?output_format=mp3_44100_128 "), "Wrong speech endpoint");
                var json = JsonData.Object(body); Check(JsonData.String(json, "text") == "Hello", "Speech text lost");
                Check(((Dictionary<string, object>)json["voice_settings"]).Count == 2, "V4 settings schema changed");
            }, reportedCreditCost: "21");
            Check(File.ReadAllText(path) == "ID3fixture", "Audio response changed");
            p.OutputFormat = "pcm_16000"; path = Path.Combine(folder, "mono.wav");
            Serve(c => c.Generate(p, null, path, CancellationToken.None), "audio/pcm", new byte[32000], null);
            using (var r = new BinaryReader(File.OpenRead(path))) { r.BaseStream.Position = 22; Check(r.ReadInt16() == 1, "Speech PCM must be mono"); Check(r.ReadInt32() == 16000, "PCM rate changed"); Check(r.BaseStream.Length == 32044, "WAV header length"); }
            p.Mode = SpeechMode.Dialogue; p.Dialogue.Add(new DialogueLine { VoiceId = "voice-b", VoiceName = "B", Text = "Hello again" }); path = Path.Combine(folder, "dialogue.wav");
            Serve(c => Check(c.Generate(p, null, path, CancellationToken.None).ReportedCredits == 32.5m, "Dialogue cost header was lost."), "audio/pcm", new byte[40], (request, body) =>
            {
                Check(request.Contains("/v1/text-to-dialogue?"), "Wrong dialogue endpoint"); var d = JsonData.Object(body); Check(d.ContainsKey("inputs") && d.ContainsKey("settings") && !d.ContainsKey("voice_settings"), "Wrong dialogue payload");
            }, reportedCreditCost: "32.5");
            p.InputFile = Path.Combine(folder, "input.wav"); File.WriteAllBytes(p.InputFile, new byte[80]); p.Mode = SpeechMode.Transcription; p.ModelId = "scribe_v2";
            var cloneProgress = new List<string>();
            Serve(c => c.Upload("/v1/voices/add", new Dictionary<string, string> { { "name", "Fixture clone" } }, new List<UploadFile> { new UploadFile("files", p.InputFile) }, CancellationToken.None, cloneProgress.Add), "application/json", Encoding.UTF8.GetBytes("{\"voice_id\":\"fixture\"}"), (request, body) =>
                Check(request.Contains("/v1/voices/add ") && body.Contains("Fixture clone") && body.Contains("name=\"files\""), "Clone upload lost its fields or samples"));
            Check(cloneProgress.Exists(x => x.Contains("100%")) && cloneProgress[cloneProgress.Count - 1].Contains(CurlTransport.UseForCurrentSystem ? "Sending samples and waiting for ElevenLabs" : "Upload sent. Waiting for ElevenLabs"), "Clone progress must distinguish upload completion from server processing");
            Serve(c => { var result = c.Generate(p, null, path, CancellationToken.None); Check(JsonData.String(JsonData.Object(result.Json), "text") == "Transcript", "Transcript was not returned as JSON"); }, "application/json", Encoding.UTF8.GetBytes("{\"text\":\"Transcript\"}"), (request, body) =>
            {
                Check(request.Contains("/v1/speech-to-text "), "Wrong transcription endpoint"); Check(body.Contains("name=\"file\"") && body.Contains("name=\"diarize\"") && body.Contains("timestamps_granularity") && body.Contains("scribe_v2"), "Missing multipart transcription fields");
            });
            p.ModelId = SpeechProject.ScribeV3; p.Language = "en"; p.SecondaryLanguages = "es, FR, es"; p.TranscriptionNumberFormat = "digits";
            Serve(c => c.Generate(p, null, path, CancellationToken.None), "application/json", Encoding.UTF8.GetBytes("{\"text\":\"42\"}"), (request, body) =>
            {
                Check(body.Contains("name=\"model_id\"\r\n\r\nscribe_v3") && body.Contains("name=\"numbers_format\"\r\n\r\ndigits"), "Scribe v3 model or number format missing");
                Check(body.Contains("name=\"secondary_language_codes\"\r\n\r\nes") && body.Contains("name=\"secondary_language_codes\"\r\n\r\nfr") && body.Split(new[] { "name=\"secondary_language_codes\"" }, StringSplitOptions.None).Length == 3, "Secondary languages must be separate, deduplicated multipart fields");
            });
            p.ModelId = "scribe_v2";
            Serve(c => c.Generate(p, null, path, CancellationToken.None), "application/json", Encoding.UTF8.GetBytes("{\"text\":\"Transcript\"}"), (request, body) =>
                Check(body.Contains("scribe_v2") && !body.Contains("numbers_format") && !body.Contains("secondary_language_codes"), "Saved v2 projects must never send v3-only settings"));
            p.Mode = SpeechMode.VoiceChanger; p.ModelId = "eleven_multilingual_sts_v2"; path = Path.Combine(folder, "changed.wav");
            p.Conversion = new VoiceConversion { Singing = true, Pitch = -2.5, Accent = "south_african", AccentPercent = 65, MelodyPercent = 50, CadencePercent = 100 };
            Serve(c => c.Generate(p, null, path, CancellationToken.None), "audio/pcm", new byte[40], (request, body) =>
            {
                Check(!body.Contains("voice_changer_mode") && !body.Contains("pitch_shift_semitones") && !body.Contains("accent_strength"), "Saved v1 conversions must omit v2 controls");
                Check(request.Contains("/v1/voice-changer/voice-a?"), "Wrong conversion endpoint"); Check(body.Contains("name=\"audio\"") && body.Contains("name=\"voice_settings\"") && body.Contains("remove_background_noise"), "Missing conversion fields");
            });
            var oldFormat = p.OutputFormat;
            p.ModelId = VoiceConversion.Model; p.OutputFormat = "pcm_48000";
            path = Path.Combine(folder, "singing.wav");
            Serve(c => c.Generate(p, null, path, CancellationToken.None), "audio/pcm", new byte[40], (request, body) =>
            {
                Check(request.Contains("/v1/voice-changer/voice-a?output_format=pcm_48000") && body.Contains("eleven_voice_changer_v2"), "Singing endpoint and model");
                Check(body.Contains("name=\"voice_changer_mode\"\r\n\r\nsinging") && body.Contains("name=\"pitch_shift_semitones\"\r\n\r\n-2.5"), "Singing and signed decimal transposition");
                Check(!body.Contains("_strength") && !body.Contains("target_accent"), "Singing must omit speech controls");
            });
            Check(BitConverter.ToInt32(File.ReadAllBytes(path), 24) == 48000, "Converted PCM must be a 48 kHz WAV");
            p.Conversion.Singing = false;
            path = Path.Combine(folder, "speaking.wav");
            Serve(c => c.Generate(p, null, path, CancellationToken.None), "audio/pcm", new byte[40], (request, body) =>
            {
                Check(body.Contains("name=\"voice_changer_mode\"\r\n\r\nspeech") && !body.Contains("pitch_shift_semitones"), "Speech must omit transposition");
                Check(body.Contains("name=\"target_accent\"\r\n\r\nsouth_african") && body.Contains("name=\"accent_strength\"\r\n\r\n0.65"), "Chosen accent and strength");
                Check(body.Contains("name=\"melody_strength\"\r\n\r\n0.5") && body.Contains("name=\"cadence_strength\"\r\n\r\n1\r\n"), "Converted melody and cadence");
            });
            p.OutputFormat = oldFormat; p.Conversion = null;
            p.Mode = SpeechMode.VoiceDesign; p.Text = "A warm British adult narrator."; p.ModelId = "eleven_ttv_v4";
            Serve(c => { var result = c.Generate(p, null, path, CancellationToken.None); Check(result.File == null && result.Json.Contains("previews"), "Voice design must return previews"); }, "application/json", Encoding.UTF8.GetBytes("{\"previews\":[]}"), (request, body) => Check(request.Contains("/v1/text-to-voice/design?") && JsonData.String(JsonData.Object(body), "model_id") == "eleven_ttv_v4" && JsonData.Bool(JsonData.Object(body), "auto_generate_text"), "Voice design request changed"));
            p.Mode = SpeechMode.VoiceRemix;
            Serve(c => c.Generate(p, null, path, CancellationToken.None), "application/json", Encoding.UTF8.GetBytes("{\"previews\":[]}"), (request, body) =>
            {
                var d = JsonData.Object(body); Check(request.Contains("/v1/text-to-voice/voice-a/remix?"), "Wrong voice remix endpoint");
                Check(JsonData.String(d, "voice_description") == p.Text && JsonData.String(d, "model_id") == "eleven_ttv_v4", "Voice remix must use the documented instruction schema");
            });
            p.Mode = SpeechMode.ForcedAlignment; p.Text = "Hello world";
            Serve(c => c.Generate(p, null, null, CancellationToken.None), "application/json", Encoding.UTF8.GetBytes("{\"words\":[{\"text\":\"Hello\",\"start\":0,\"end\":1},{\"text\":\"world\",\"start\":1,\"end\":2}]}"), (request, body) =>
                Check(request.Contains("/v1/forced-alignment ") && body.Contains("name=\"file\"") && body.Contains("Hello world") && !body.Contains("model_id"), "Wrong alignment multipart fields"));
            p.Mode = SpeechMode.VoiceIsolation; path = Path.Combine(folder, "isolated.wav");
            var wave = new MemoryStream(); SpeechClient.WriteWaveHeader(wave, 16000, 1, 0);
            Serve(c => c.Generate(p, null, path, CancellationToken.None), "audio/wav", wave.ToArray(), (request, body) =>
                Check(request.Contains("/v1/audio-isolation ") && body.Contains("name=\"audio\"") && body.Contains("file_format") && !body.Contains("voice_settings"), "Wrong isolation multipart fields"));
            Check(File.ReadAllBytes(path).Length == 44, "Isolation must preserve the supplied WAV header");
            path = Path.Combine(folder, "isolated-mp3.wav");
            Serve(c => { var r = c.Generate(p, null, path, CancellationToken.None); Check(Path.GetExtension(r.File) == ".mp3" && !File.Exists(path), "Isolation must name the actual returned MP3 format"); }, "audio/mpeg", Encoding.ASCII.GetBytes("ID3fixtureaudio"), null);
            path = Path.Combine(folder, "dictionary.pls");
            Serve(c => c.Download("/v1/pronunciation-dictionaries/id/version/download", path, CancellationToken.None), "application/pls+xml", Encoding.UTF8.GetBytes("<lexicon/>"), null);
            Check(File.ReadAllText(path) == "<lexicon/>", "PLS export must preserve XML");
            var curl = Environment.GetEnvironmentVariable("ELEVENLABS_TEST_CURL_EXE");
            if (!string.IsNullOrEmpty(curl))
            {
                var previousPath = CurlTransport.TestExecutablePath;
                var previousForce = CurlTransport.TestForceCurl;
                var previousHttp = CurlTransport.TestAllowHttp;
                try
                {
                    CurlTransport.TestExecutablePath = curl;
                    CurlTransport.TestForceCurl = true;
                    CurlTransport.TestAllowHttp = true;
                    Serve(c => c.Delete("/v1/voices/disposable", CancellationToken.None), "application/json", new byte[0],
                        (request, body) => Check(request.StartsWith("DELETE "), "Windows 7 delete method lost"), 204);
                }
                finally
                {
                    CurlTransport.TestExecutablePath = previousPath;
                    CurlTransport.TestForceCurl = previousForce;
                    CurlTransport.TestAllowHttp = previousHttp;
                }
            }
            Serve(c => c.Delete("/v1/voices/disposable", CancellationToken.None), "application/json", new byte[0], (request, body) => Check(request.StartsWith("DELETE "), "Delete method lost"), 204);
            bool rejected = false;
            Serve(c => { try { c.Get("/v1/models", CancellationToken.None); } catch (ElevenLabsApiException e) { rejected = e.StatusCode == HttpStatusCode.InternalServerError; } }, "application/json", Encoding.UTF8.GetBytes("{\"detail\":{\"message\":\"Fixture failure\"}}"), null, 500);
            Check(rejected, "Service error status lost");
            rejected = false;
            Serve(c => { try { c.Get("/v1/models", CancellationToken.None); } catch (ElevenLabsApiException e) { rejected = (int)e.StatusCode == 302; } }, "text/plain", new byte[0], null, 302);
            Check(rejected, "Authenticated redirect must fail closed");
            path = Path.Combine(folder, "existing.mp3"); File.WriteAllText(path, "Keep existing"); rejected = false;
            Serve(c => { try { c.Download("/audio", path, CancellationToken.None); } catch (IOException) { rejected = true; } }, "audio/mpeg", new byte[30], null);
            Check(rejected && File.ReadAllText(path) == "Keep existing", "Existing output overwritten");
            Check(Directory.GetFiles(folder, "*.partial").Length == 0, "Failed download left partial files");
            using (var cancelled = new CancellationTokenSource()) { cancelled.Cancel(); try { new SpeechClient("fixture").Get("/v1/models", cancelled.Token); throw new Exception("Cancelled request sent"); } catch (OperationCanceledException) { checks++; } }
            return checks;
        }
        private static void TestCatalogPages()
        {
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            foreach (var kind in new[] { "Voices", "History", "Dictionaries", "Shared" })
            using (var player = new Playback())
            using (var form = new CatalogForm(kind == "Shared" ? "Voices" : kind, new SpeechClient(""), new AppSettings(), player, new SpeechProject()))
            {
                if (kind == "Shared") ((System.Windows.Forms.CheckBox)typeof(CatalogForm).GetField("shared", flags).GetValue(form)).Checked = true;
                var list = (System.Windows.Forms.ListBox)typeof(CatalogForm).GetField("list", flags).GetValue(form);
                var previous = (System.Windows.Forms.Button)typeof(CatalogForm).GetField("previousPage", flags).GetValue(form);
                var next = (System.Windows.Forms.Button)typeof(CatalogForm).GetField("nextPage", flags).GetValue(form);
                Action<CatalogPageMove, string, bool, string> load = (move, id, more, expected) => {
                    string key = kind == "History" ? "history" : kind == "Dictionaries" ? "pronunciation_dictionaries" : "voices";
                    string idKey = kind == "History" ? "history_item_id" : kind == "Dictionaries" ? "id" : "voice_id";
                    var response = "{\"" + key + "\":[{\"" + idKey + "\":\"" + id + "\",\"name\":\"Fixture\",\"voice_name\":\"Fixture\",\"text\":\"Fixture\"}],\"has_more\":" + (more ? "true" : "false") + ",\"next_page_token\":\"" + id + "\",\"next_cursor\":\"" + id + "\",\"last_history_item_id\":\"" + id + "\"}";
                    Serve(client => {
                        typeof(CatalogForm).GetField("client", flags).SetValue(form, client);
                        var task = (Task)typeof(CatalogForm).GetMethod("LoadPage", flags).Invoke(form, new object[] { move });
                        var clock = System.Diagnostics.Stopwatch.StartNew();
                        while (!task.IsCompleted && clock.ElapsedMilliseconds < 3000) { System.Windows.Forms.Application.DoEvents(); Thread.Sleep(5); }
                        Check(task.IsCompleted, "Catalogue request timed out."); task.GetAwaiter().GetResult();
                    }, "application/json", Encoding.UTF8.GetBytes(response), (request, body) => {
                        Check(request.StartsWith(expected + " "), "Wrong catalogue cursor: " + request.Split('\r')[0]);
                    });
                    Check(list.Items.Count == 1 && ((NamedItem)list.Items[0]).Id == id, "Catalogue did not replace the displayed page.");
                };
                string path = kind == "History" ? "/v1/history?page_size=100" : kind == "Dictionaries" ? "/v1/pronunciation-dictionaries?page_size=100" : kind == "Shared" ? "/v1/shared-voices?page_size=100&search=" : "/v2/voices?page_size=100&search=";
                string parameter = kind == "History" ? "&start_after_history_item_id=" : kind == "Dictionaries" ? "&cursor=" : kind == "Shared" ? "&page=" : "&next_page_token=";
                load(CatalogPageMove.Refresh, "first", true, "GET " + path);
                Check(!previous.Enabled && next.Enabled, "First-page buttons are incorrect.");
                load(CatalogPageMove.Next, "last", false, "GET " + path + parameter + (kind == "Shared" ? "1" : "first"));
                Check(previous.Enabled && !next.Enabled, "Last-page buttons are incorrect.");
                using (var dismiss = new System.Windows.Forms.Timer { Interval = 30 })
                {
                    bool explained = false;
                    dismiss.Tick += delegate {
                        foreach (System.Windows.Forms.Form window in System.Windows.Forms.Application.OpenForms)
                            if (window is ApiKeyTestResultForm && window.Owner == form) { explained = true; window.Close(); break; }
                    };
                    dismiss.Start();
                    Serve(client => {
                        typeof(CatalogForm).GetField("client", flags).SetValue(form, client);
                        var task = (Task)typeof(CatalogForm).GetMethod("LoadPage", flags).Invoke(form, new object[] { CatalogPageMove.Previous });
                        var clock = System.Diagnostics.Stopwatch.StartNew();
                        while (!task.IsCompleted && clock.ElapsedMilliseconds < 3000) { System.Windows.Forms.Application.DoEvents(); Thread.Sleep(5); }
                        Check(task.IsCompleted, "Failed-page request did not finish."); task.GetAwaiter().GetResult();
                    }, "application/json", Encoding.UTF8.GetBytes("{\"detail\":\"Fixture failure\"}"), null, 500);
                    Check(explained && previous.Enabled && !next.Enabled && ((NamedItem)list.Items[0]).Id == "last", "Failed requests must explain the error and preserve page/buttons.");
                }
                load(CatalogPageMove.Previous, "first", true, "GET " + path);
                Check(!previous.Enabled && next.Enabled, "Previous did not restore first-page buttons.");
                ((System.Windows.Forms.TextBox)typeof(CatalogForm).GetField("search", flags).GetValue(form)).Text = "new query";
                Check(!previous.Enabled && !next.Enabled, "Edited queries must not use stale page tokens.");
            }
        }
        private static void TestHistoryPlayback()
        {
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var folder = Path.Combine(AppPaths.AppFolder, "History playback"); Directory.CreateDirectory(folder);
            var wave = new MemoryStream(); SpeechClient.WriteWaveHeader(wave, 48000, 1, 9600); wave.Position = 44; wave.Write(new byte[9600], 0, 9600);
            foreach (var format in new[] { "pcm_48000", "mp3_44100_128" })
            using (var player = new Playback())
            using (var form = new CatalogForm("History", new SpeechClient(""), new AppSettings { DefaultOutputFolder = folder }, player, new SpeechProject()))
            {
                var list = (System.Windows.Forms.ListBox)typeof(CatalogForm).GetField("list", flags).GetValue(form);
                list.Items.Add(new NamedItem { Id = "recording", Name = "History fixture", Data = new Dictionary<string, object> { { "output_format", format } } }); list.SelectedIndex = 0;
                string played = null, requestLine = null, requestBody = null;
                Playback.TestPlay = (path, device) => played = path;
                try {
                    Serve(client => {
                        typeof(CatalogForm).GetField("client", flags).SetValue(form, client);
                        var task = (Task)typeof(CatalogForm).GetMethod("DownloadHistory", flags).Invoke(form, new object[] { true });
                        var clock = System.Diagnostics.Stopwatch.StartNew();
                        while (!task.IsCompleted && clock.ElapsedMilliseconds < 3000) { System.Windows.Forms.Application.DoEvents(); Thread.Sleep(5); }
                        Check(task.IsCompleted, "History playback request did not finish."); task.GetAwaiter().GetResult();
                    }, "audio/wav", wave.ToArray(), (request, body) => { requestLine = request.Split('\r')[0]; requestBody = body; });
                    Check(requestLine.StartsWith("POST /v1/history/download "), "History playback must request a playable WAV export, not raw stored PCM.");
                    var payload = JsonData.Object(requestBody);
                    Check(JsonData.String(payload, "output_format") == "wav" && requestBody.Contains("recording"), "History export must specify one recording and WAV.");
                    Check(played != null && Path.GetExtension(played) == ".wav", "History playback must use the actual WAV extension.");
                    using (var reader = new NAudio.Wave.WaveFileReader(played)) Check(reader.WaveFormat.SampleRate == 48000 && reader.WaveFormat.Channels == 1 && reader.Length == 9600, "History export lost its playable header, rate, channels or samples.");
                }
                finally { Playback.TestPlay = null; }
            }
            var rejectedPath = Path.Combine(folder, "rejected.wav");
            foreach (var invalid in new[] { new byte[16], Encoding.ASCII.GetBytes("PK fake archive instead of a single WAV recording") }) {
                bool rejected = false;
                Serve(client => { try { client.DownloadHistory("recording", rejectedPath, CancellationToken.None); } catch (InvalidDataException) { rejected = true; } }, "application/octet-stream", invalid, null);
                Check(rejected && !File.Exists(rejectedPath) && Directory.GetFiles(folder, "*.partial").Length == 0, "Invalid history exports must be rejected without retaining partial or mislabeled audio.");
            }
            var existing = Path.Combine(folder, "existing.wav"); File.WriteAllText(existing, "Keep this recording");
            Serve(client => { bool rejected = false; try { client.DownloadHistory("recording", existing, CancellationToken.None); } catch (IOException) { rejected = true; } Check(rejected && File.ReadAllText(existing) == "Keep this recording", "History downloads must not overwrite existing recordings."); }, "audio/wav", wave.ToArray(), null);
        }
        private static void TestHistoryMetadata()
        {
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var response = "{\"history\":[" +
                "{\"history_item_id\":\"nested\",\"voice_name\":null,\"text\":null,\"source\":\"TTS\",\"model_id\":\"eleven_v4\",\"dialogue\":[{\"voice_name\":\"Alice\",\"text\":\"First line.\\nSecond line." + new string('x', 200) + "\"},{\"voice_name\":\"Bob\",\"text\":\"Later searchable words.\"}]} ," +
                "{\"history_item_id\":\"legacy\",\"voice_name\":\"Rachel\",\"text\":\"Older speech.\",\"model_id\":\"eleven_multilingual_v2\"}," +
                "{\"history_item_id\":\"unnamed\",\"source\":\"STS\",\"date_unix\":1793142000,\"dialogue\":[{\"voice_name\":null,\"text\":\"Words without a voice name.\"}]}," +
                "{\"history_item_id\":\"empty\",\"voice_name\":null,\"text\":null,\"dialogue\":null,\"source\":\"STS\",\"date_unix\":1793142000}" +
                "],\"has_more\":false}";
            using (var player = new Playback())
            using (var form = new CatalogForm("History", new SpeechClient(""), new AppSettings(), player, new SpeechProject()))
            {
                var list = (System.Windows.Forms.ListBox)typeof(CatalogForm).GetField("list", flags).GetValue(form);
                var details = (System.Windows.Forms.TextBox)typeof(CatalogForm).GetField("description", flags).GetValue(form);
                Action load = () => Serve(client => {
                    typeof(CatalogForm).GetField("client", flags).SetValue(form, client);
                    var task = (Task)typeof(CatalogForm).GetMethod("LoadPage", flags).Invoke(form, new object[] { CatalogPageMove.Refresh });
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    while (!task.IsCompleted && clock.ElapsedMilliseconds < 3000) { System.Windows.Forms.Application.DoEvents(); Thread.Sleep(5); }
                    Check(task.IsCompleted, "History metadata request timed out."); task.GetAwaiter().GetResult();
                }, "application/json", Encoding.UTF8.GetBytes(response), null);
                load();
                Check(list.Items.Count == 4, "History must retain records with missing optional fields.");
                var first = (NamedItem)list.Items[0];
                Check(first.Name.Contains("Alice") && first.Name.Contains("Bob") && first.Name.Contains("First line."), "History must read voice names and speech from dialogue, including TTS records.");
                Check(!first.Name.Contains("\n") && !first.Name.Contains("\r"), "History labels must be single-line.");
                Check(details.Text.Contains("Alice: First line.\r\nSecond line.") && details.Text.Contains("Bob: Later searchable words.") && details.Text.Contains("eleven_v4"), "History details must retain every speaker, line and model.");
                Check(((NamedItem)list.Items[1]).Name == "Rachel - Older speech.", "Legacy history labels must still work.");
                Check(((NamedItem)list.Items[2]).Name.Contains("Words without a voice name."), "Missing voice names must not discard text.");
                Check(((NamedItem)list.Items[3]).Name.Contains("Voice conversion") && ((NamedItem)list.Items[3]).Name.Contains("2026"), "Text-free history must have a useful type/date label.");
                ((System.Windows.Forms.TextBox)typeof(CatalogForm).GetField("search", flags).GetValue(form)).Text = "Later searchable";
                load();
                Check(list.Items.Count == 1 && ((NamedItem)list.Items[0]).Id == "nested", "History search must include later dialogue turns.");
            }
        }
        private static void Serve(Action<SpeechClient> action, string type, byte[] payload, Action<string, string> inspect, int status = 200, string reportedCreditCost = null)
        {
            var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start(); int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var server = Task.Run(() =>
            {
                using (var socket = listener.AcceptTcpClient()) using (var stream = socket.GetStream())
                {
                    stream.ReadTimeout = stream.WriteTimeout = 5000;
                    var headers = new MemoryStream(); int b;
                    while ((b = stream.ReadByte()) >= 0) { headers.WriteByte((byte)b); if (headers.Length > 65536) throw new Exception("Unbounded fixture header"); var bytes = headers.GetBuffer(); int n = (int)headers.Length; if (n >= 4 && bytes[n - 4] == 13 && bytes[n - 3] == 10 && bytes[n - 2] == 13 && bytes[n - 1] == 10) break; }
                    string header = Encoding.ASCII.GetString(headers.ToArray()); int length = 0;
                    foreach (var line in header.Split(new[] { "\r\n" }, StringSplitOptions.None)) if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) length = int.Parse(line.Substring(15).Trim());
                    if (length > 1024 * 1024) throw new Exception("Fixture body too large");
                    var body = new byte[length]; int read = 0; while (read < length) { int n = stream.Read(body, read, length - read); if (n == 0) throw new EndOfStreamException(); read += n; }
                    if (inspect != null) inspect(header, Encoding.UTF8.GetString(body));
                    var costHeader = reportedCreditCost == null ? "" : "Character-Cost: " + reportedCreditCost + "\r\n";
                    var response = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + " Fixture\r\nContent-Type: " + type + "\r\nContent-Length: " + payload.Length + "\r\nConnection: close\r\n" + (status == 302 ? "Location: https://example.invalid/\r\n" : "") + costHeader + "\r\n");
                    stream.Write(response, 0, response.Length); stream.Write(payload, 0, payload.Length);
                }
            });
            try { action(new SpeechClient("fixture-not-a-key", "http://127.0.0.1:" + port)); if (!server.Wait(6000)) throw new Exception("Fixture server did not finish"); }
            finally { listener.Stop(); if (!server.IsCompleted) try { server.Wait(6000); } catch (AggregateException) { } }
        }
    }
}
