using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace AmqTool
{
    /// <summary>
    /// Uploads to litterbox.catbox.moe (temporary hosting, what AMQ uploads use now). Litterbox deletes files
    /// after 72h, so a link saved in a job can expire.
    /// </summary>
    public static class Litterbox
    {
        // Set AMQTOOL_LITTERBOX_URL to a local fake api.php to test uploads without uploading anything
        static string ApiUrl => Environment.GetEnvironmentVariable("AMQTOOL_LITTERBOX_URL") ?? "https://litterbox.catbox.moe/resources/internals/api.php";

        /// <param name="progress">gets the bytes sent so far, several times per second</param>
        /// <returns>ok + the link, or !ok + a short, readable reason why it failed. Never throws.</returns>
        public static async Task<(bool ok, string text)> UploadAsync(string filePath, IProgress<long> progress = null)
        {
            try
            {
                using (File.OpenRead(filePath)) { } // a missing or locked file gets its own message
            }
            catch (Exception ex)
            {
                return (false, $"Could not read the file: {ex.Message}");
            }

            string ext = Path.GetExtension(filePath).TrimStart('.');
            string t = ((int)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds).ToString();

            try
            {
                using (var stuck = new CancellationTokenSource(patience))
                using (var formContent = new MultipartFormDataContent())
                using (var c = new HttpClient { Timeout = Timeout.InfiniteTimeSpan }) // a big file on a slow connection can take long, "stuck" gives up instead
                {
                    formContent.Add(new StringContent("fileupload"), "reqtype");
                    formContent.Add(new StringContent("72h"), "time");

                    var fileContent = new FileUpload(filePath, sent =>
                    {
                        stuck.CancelAfter(patience); // still moving
                        progress?.Report(sent);
                    });
                    fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                    formContent.Add(fileContent, "fileToUpload", $"{t}.{ext}");

                    using (var res = await c.PostAsync(ApiUrl, formContent, stuck.Token))
                    {
                        string body = ((await res.Content.ReadAsStringAsync()) ?? "").Trim();
                        if (!res.IsSuccessStatusCode)
                        {
                            string said = Readable(body);
                            return (false, $"Litterbox answered with an error: HTTP {(int)res.StatusCode} {res.ReasonPhrase}"
                                + (said != "" ? $"\n\nIt said: {said}" : "")
                                + "\n\nLitterbox is probably down or overloaded right now, try again later.");
                        }
                        // a working upload answers with just the link. Anything else (an error text, a maintenance page...) is a failure
                        if (!Uri.TryCreate(body, UriKind.Absolute, out var uri) || (uri.Scheme != "https" && uri.Scheme != "http") || body.Any(char.IsWhiteSpace))
                        {
                            string said = Readable(body);
                            return (false, "Litterbox did not send back a link" + (said != "" ? $", it said: {said}" : " (empty answer).")
                                + "\n\nLitterbox is probably down or having problems right now, try again later.");
                        }
                        return (true, body);
                    }
                }
            }
            catch (TaskCanceledException)
            {
                return (false, $"Nothing happened for {patience.TotalMinutes:0} minutes (timeout). Litterbox is probably down or very slow right now.");
            }
            catch (Exception ex)
            {
                return (false, $"Could not reach litterbox: {Messages(ex)}\n\nCheck your internet connection. If that's fine, litterbox is probably down right now.");
            }
        }

        /// <summary>How long an upload may go without sending anything or getting an answer</summary>
        static readonly TimeSpan patience = TimeSpan.FromMinutes(10);

        /// <summary>Sends a file in small pieces straight from the disk and tells how much is out already</summary>
        class FileUpload : HttpContent
        {
            readonly string path;
            readonly long length;
            readonly Action<long> report;

            public FileUpload(string path, Action<long> report)
            {
                this.path = path;
                this.report = report;
                length = new FileInfo(path).Length;
            }

            protected override async Task SerializeToStreamAsync(Stream stream, TransportContext context)
            {
                using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, useAsync: true))
                {
                    var piece = new byte[32 * 1024];
                    long sent = 0;
                    int lastReport = Environment.TickCount - 1000, n;
                    while ((n = await file.ReadAsync(piece, 0, piece.Length).ConfigureAwait(false)) > 0)
                    {
                        await stream.WriteAsync(piece, 0, n).ConfigureAwait(false);
                        sent += n;
                        if (sent < length && unchecked(Environment.TickCount - lastReport) < 100) continue;
                        lastReport = Environment.TickCount;
                        report(sent);
                    }
                }
            }

            // Known in advance, so it doesn't have to be collected in memory first (which would also make the progress useless)
            protected override bool TryComputeLength(out long length)
            {
                length = this.length;
                return true;
            }
        }

        /// <summary>The real reason ("Unable to connect to the remote server") is usually in an inner exception, not in the outer "An error occurred while sending the request."</summary>
        static string Messages(Exception ex)
        {
            var parts = new System.Collections.Generic.List<string>();
            for (var e = ex; e != null; e = e.InnerException)
                if (!string.IsNullOrWhiteSpace(e.Message) && !parts.Contains(e.Message.Trim())) parts.Add(e.Message.Trim());
            return string.Join(" -> ", parts);
        }

        /// <summary>Error pages (e.g. Cloudflare's "Bad gateway") are big HTML documents. Keep just the text, and not too much of it.</summary>
        static string Readable(string body, int max = 400)
        {
            if (string.IsNullOrWhiteSpace(body)) return "";
            string s = Regex.Replace(body, @"<(script|style|head)\b.*?</\1\s*>", " ", RegexOptions.Singleline | RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"<[^>]*>", " ");
            s = WebUtility.HtmlDecode(s);
            // its error pages have the visitor's IP address in them, and people post screenshots of the popup
            s = Regex.Replace(s, @"\b\d{1,3}(\.\d{1,3}){3}\b|\b([0-9a-f]{1,4}:+){3,7}[0-9a-f]{0,4}", " ", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\s+", " ").Trim();
            return s.Length > max ? s.Substring(0, max) + "..." : s;
        }

        /// <summary>
        /// True only when the host clearly says the file is gone (404/410). No internet, timeouts etc. count as
        /// "still there", so a link never gets thrown away just because the check itself failed.
        /// </summary>
        public static async Task<bool> IsExpiredAsync(string link)
        {
            try
            {
                using (var c = new HttpClient { Timeout = TimeSpan.FromSeconds(10) })
                using (var res = await c.SendAsync(new HttpRequestMessage(HttpMethod.Head, link)))
                    return res.StatusCode == HttpStatusCode.NotFound || res.StatusCode == HttpStatusCode.Gone;
            }
            catch
            {
                return false;
            }
        }
    }
}
