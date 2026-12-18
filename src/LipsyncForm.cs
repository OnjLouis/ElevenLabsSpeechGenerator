using System;
using System.Drawing;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ElevenLabsSpeechGenerator
{
    internal sealed class LipsyncForm : Form
    {
        private readonly SpeechClient client;
        private readonly string folder;
        private readonly string jobs = Path.Combine(AppPaths.UserFolder, "Lipsync jobs");
        private readonly bool completionSound;
        private readonly TextBox video = Ui.Text("Source video", false);
        private readonly TextBox audio = Ui.Text("Replacement audio", false);
        private readonly AccessibleStatusTextBox status = new AccessibleStatusTextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, AccessibleName = "Lipsync status", Dock = DockStyle.Fill };
        private readonly Button start, stop, open, fresh, back;
        private LipsyncJob job;
        private CancellationTokenSource operation;
        private bool closeWhenStopped;

        internal LipsyncForm(SpeechClient client, string outputFolder, string source, string dub, bool completionSound)
        {
            this.client = client; this.completionSound = completionSound;
            folder = Path.Combine(outputFolder, "Lipsync");
            Text = AccessibleName = "Lipsync video";
            Size = new Size(850, 440); MinimumSize = new Size(640, 360);
            StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false; MinimizeBox = false; MaximizeBox = false;
            var root = Ui.Layout(2);
            var limit = CurlTransport.UseForCurrentSystem ? "The whole upload must fit within 25 MB on Windows 7." : "Local files up to 500 MB each.";
            video.AccessibleDescription = "Local video or public HTTPS URL. Up to 60 minutes at 1080p or 15 minutes above 1080p up to 4K. " + limit;
            audio.AccessibleDescription = "Optional dub, recording or public HTTPS URL. Must be no longer than the video. Leave blank for the original audio. " + limit;
            Ui.Row(root, "Source &video:", SourceRow(video, "Browse v&ideo...", "Choose the original video. No upload until you confirm."));
            Ui.Row(root, "Replacement &audio:", SourceRow(audio, "Browse a&udio...", "Choose a replacement soundtrack. No upload until you confirm."));
            status.AccessibleDescription = "Job ID, progress, errors and saved MP4 path. Stop waiting leaves accepted jobs on ElevenLabs.";
            int row = root.RowCount++; root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.Controls.Add(status, 0, row); root.SetColumnSpan(status, 2);
            var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
            start = Ui.Button("Start &Lipsync", async () => await Start());
            start.AccessibleDescription = "Ctrl+Enter. Start asks before spending credits. Resume checks an existing job without another charge.";
            stop = Ui.Button("Stop &waiting", () => { if (operation != null) operation.Cancel(); });
            open = Ui.Button("&Open Lipsync job...", OpenJob);
            open.AccessibleDescription = "Select a saved Lipsync job to resume or download it again.";
            fresh = Ui.Button("&New Lipsync", () => Prepare(source, dub));
            fresh.AccessibleDescription = "Prepare a separate job using the current dubbing sources when available. No jobs are deleted.";
            back = Ui.Button("&Back to dubbing", Close);
            back.AccessibleDescription = "Return to Automatic dubbing.";
            buttons.Controls.AddRange(new Control[] { start, stop, open, fresh, back });
            row = root.RowCount++; root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.Controls.Add(buttons, 0, row); root.SetColumnSpan(buttons, 2);
            Controls.Add(root); CancelButton = back;
            FormClosing += delegate(object sender, FormClosingEventArgs e) {
                if (operation == null) return;
                e.Cancel = true; closeWhenStopped = true; operation.Cancel();
            };
            Prepare(source, dub);
            Shown += delegate { video.Focus(); };
        }

        private Control SourceRow(TextBox box, string label, string help)
        {
            var row = new TableLayoutPanel { ColumnCount = 2, AutoSize = true };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var browse = Ui.Button(label, () => {
                using (var panel = new OpenFileDialog {
                    Filter = box == video ? "Video|*.mp4;*.mov;*.mkv;*.webm;*.avi;*.m4v|All files|*.*" : "Audio|*.flac;*.wav;*.mp3;*.m4a;*.ogg;*.aac|All files|*.*"
                }) if (panel.ShowDialog(this) == DialogResult.OK) box.Text = panel.FileName;
                box.Focus();
            });
            box.Dock = DockStyle.Fill; browse.AccessibleDescription = help;
            row.Controls.Add(box); row.Controls.Add(browse);
            return row;
        }

        private void Prepare(string source, string dub)
        {
            job = null; video.Text = source; audio.Text = dub;
            status.UpdateReadableText("Check the sources. Leave replacement audio blank to use the video's own audio. Lipsync spends credits separately from dubbing.");
            Bind(); video.Focus();
        }

        private void Bind()
        {
            bool idle = operation == null;
            video.Parent.Enabled = audio.Parent.Enabled = idle && job == null;
            start.Text = job == null ? "Start &Lipsync" : "&Resume Lipsync";
            start.Enabled = open.Enabled = fresh.Enabled = idle; stop.Enabled = !idle;
        }

        private void OpenJob()
        {
            using (var panel = new OpenFileDialog { InitialDirectory = jobs, Filter = "Lipsync jobs|*.lipsync.json" })
            {
                if (panel.ShowDialog(this) != DialogResult.OK) return;
                try {
                    job = LipsyncJob.Read(panel.FileName);
                    video.Clear(); audio.Clear();
                    status.UpdateReadableText("Saved Lipsync job: " + job.Id + ". Resume checks this job without submitting another.");
                    Bind(); start.Focus();
                } catch (Exception ex) { Ui.Result(this, "Cannot open Lipsync job", ex.Message); }
            }
        }

        private async Task Start()
        {
            if (operation != null) return;
            LipsyncInput input = null;
            var source = video.Text.Trim().Trim('"'); var track = audio.Text.Trim().Trim('"');
            try {
                if (job == null) input = new LipsyncInput(source, track);
                Directory.CreateDirectory(jobs); Directory.CreateDirectory(folder);
            } catch (Exception ex) { Ui.Result(this, "Cannot start Lipsync", ex.Message); return; }
            if (job == null) {
                var question = "Video: " + source + "\r\nAudio: " + (track.Length == 0 ? "Use the video's own audio" : track) +
                    "\r\n\r\nSend these sources to ElevenLabs? Confirm you have permission and speaker consent. Lipsync spends credits separately from dubbing, based on video duration and resolution. 4K costs 1.5 times the standard rate. Stopping does not cancel an accepted job or its charge.";
                if (MessageBox.Show(this, question, "Confirm paid Lipsync", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            }
            operation = new CancellationTokenSource(); Bind(); status.Focus();
            var token = operation.Token;
            try {
                if (job == null) {
                    status.UpdateReadableText("Submitting video to ElevenLabs.");
                    job = await Task.Run(() => input.Submit(client, token));
                }
                status.UpdateReadableText("Lipsync job: " + job.Id);
                job.Save(jobs);
                var output = await job.Wait(client, folder, state => status.UpdateReadableText(status.Text + "\r\nStatus: " + state), token);
                status.UpdateReadableText(status.Text + "\r\nLipsync complete. Saved " + output);
                if (completionSound) System.Media.SystemSounds.Asterisk.Play();
                Ui.Result(this, "Lipsync complete", "Saved " + output);
            } catch (Exception ex) {
                var api = ex as ElevenLabsApiException;
                var message = token.IsCancellationRequested ? "Stopped waiting." : ex.Message;
                if (api != null && (api.StatusCode == HttpStatusCode.Unauthorized || api.StatusCode == HttpStatusCode.Forbidden))
                    message = "ElevenLabs denied Lipsync access. Check your API key and plan. Restricted keys need Lipsync read access for status and write access to create jobs.";
                message += job == null ? "\r\nCheck ElevenLabs before submitting again. An interrupted upload may already have been accepted." : "\r\nResume checks the same job without submitting another.";
                status.UpdateReadableText(status.Text + "\r\n" + message);
                if (!token.IsCancellationRequested) Ui.Result(this, "Lipsync could not finish", message);
            } finally {
                operation.Dispose(); operation = null; Bind();
                if (closeWhenStopped) Close(); else status.Focus();
            }
        }

        protected override bool ProcessCmdKey(ref Message message, Keys keys)
        {
            if (keys == (Keys.Control | Keys.Enter)) { start.PerformClick(); return true; }
            return base.ProcessCmdKey(ref message, keys);
        }
    }
}
