using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace ElevenLabsSpeechGenerator
{
    internal sealed class LipsyncInput
    {
        private readonly Dictionary<string, string> fields = new Dictionary<string, string> { { "model_id", "eleven_lipsync_v1" } };
        private readonly List<UploadFile> files = new List<UploadFile>();

        internal LipsyncInput(string video, string audio)
        {
            Add("video", video);
            if (!string.IsNullOrEmpty(audio)) Add("audio", audio);
        }

        private void Add(string kind, string source)
        {
            Uri url;
            if (Uri.TryCreate(source, UriKind.Absolute, out url) && url.Scheme == Uri.UriSchemeHttps &&
                !string.IsNullOrEmpty(url.Host) && string.IsNullOrEmpty(url.UserInfo))
            {
                fields.Add(kind + "_url", source);
                return;
            }
            if (string.IsNullOrEmpty(source) || source.Length < 3 || source[1] != ':' ||
                (source[2] != '\\' && source[2] != '/') || !File.Exists(source))
                throw new InvalidDataException("Choose a local " + kind + " file or enter a public HTTPS URL without a username or password.");
            var info = new FileInfo(source);
            if (info.Length == 0 || info.Length > 500L * 1024 * 1024)
                throw new InvalidDataException("Choose a nonempty " + kind + " file up to 500 MB.");
            files.Add(new UploadFile(kind + "_file", info.FullName));
        }

        internal LipsyncJob Submit(SpeechClient client, CancellationToken token)
        {
            var response = JsonData.Object(client.Upload("/v1/lipsync", fields, files, token));
            var id = JsonData.String(response, "lipsync_id");
            if (!DubbingJob.ValidId(id)) throw new InvalidDataException("ElevenLabs did not return a usable Lipsync job ID.");
            return new LipsyncJob { Id = id };
        }
    }

    internal sealed class LipsyncJob
    {
        public string Id { get; set; }

        private void Validate()
        {
            if (!DubbingJob.ValidId(Id)) throw new InvalidDataException("Invalid Lipsync job ID.");
        }

        internal void Save(string folder)
        {
            Validate();
            Directory.CreateDirectory(folder);
            var data = ReadableJson.Format(JsonData.Encode(this));
            FileNames.AtomicText(Path.Combine(folder, Id + ".lipsync.json"), data);
            FileNames.AtomicText(Path.Combine(folder, "Last.lipsync.json"), data);
        }

        internal static LipsyncJob Read(string path)
        {
            if (new FileInfo(path).Length > 4096) throw new InvalidDataException("The Lipsync job file is too large.");
            var job = JsonData.Serializer().Deserialize<LipsyncJob>(File.ReadAllText(path));
            if (job == null) throw new InvalidDataException("Not a Lipsync job.");
            job.Validate();
            return job;
        }

        internal Uri Check(SpeechClient client, CancellationToken token, out string state)
        {
            Validate();
            try { return Result(client.Get("/v1/lipsync/" + Id, token), out state); }
            catch (ElevenLabsApiException ex)
            {
                if (ex.StatusCode != System.Net.HttpStatusCode.NotFound) throw;
                throw new InvalidDataException("ElevenLabs could not find this Lipsync job. Check the job ID and account. Jobs normally expire 48 hours after finishing. Any MP4 you already saved is still on your computer.", ex);
            }
        }

        internal static Uri Result(string json, out string state)
        {
            var data = JsonData.Object(json);
            state = JsonData.String(data, "status");
            object value;
            switch (state)
            {
                case "preparing": case "queued": case "processing": return null;
                case "rejected": case "failed":
                    data.TryGetValue("error", out value);
                    string detail = value as string ?? JsonData.String(value as Dictionary<string, object>, "message");
                    throw new InvalidDataException("Lipsync " + state + ". " + (string.IsNullOrEmpty(detail) ? "Check the video, audio and duration limits." : detail));
                case "completed":
                    data.TryGetValue("outputs", out value);
                    Uri uri;
                    if (!Uri.TryCreate(JsonData.String(value as Dictionary<string, object>, "synced_video"), UriKind.Absolute, out uri) ||
                        uri.Scheme != Uri.UriSchemeHttps || string.IsNullOrEmpty(uri.Host) || !string.IsNullOrEmpty(uri.UserInfo))
                        throw new InvalidDataException("The job did not provide a secure video download.");
                    var expiry = JsonData.String(data, "expires_at");
                    DateTimeOffset date;
                    if (DateTimeOffset.TryParseExact(expiry, new[] { "yyyy-MM-dd'T'HH:mm:ssK", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK" },
                        CultureInfo.InvariantCulture, DateTimeStyles.None, out date) &&
                        (expiry.EndsWith("Z", StringComparison.Ordinal) || expiry.LastIndexOfAny(new[] { '+', '-' }) > 18))
                        state += ". This job expires " + date.LocalDateTime.ToString("f", CultureInfo.CurrentCulture) + " local time.";
                    return uri;
                default: throw new InvalidDataException("Unrecognised Lipsync status.");
            }
        }

        internal async Task<string> Wait(SpeechClient client, string folder, Action<string> progress, CancellationToken token)
        {
            var start = DateTime.UtcNow;
            string previous = "";
            while (DateTime.UtcNow - start < TimeSpan.FromHours(2))
            {
                token.ThrowIfCancellationRequested();
                string state = "";
                var uri = await Task.Run(() => Check(client, token, out state));
                if (previous != state) { progress(state); previous = state; }
                if (uri != null)
                {
                    var path = FileNames.Next(folder, "Lipsync " + Id, ".mp4");
                    return await Task.Run(() => DubbingService.Download(uri, path, token));
                }
                await Task.Delay(5000, token);
            }
            throw new TimeoutException("Stopped waiting after two hours. Resume this Lipsync job later.");
        }
    }
}
