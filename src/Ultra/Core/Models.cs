using System;
using System.Collections.Generic;

namespace Ultra.Core
{
    internal enum MediaKind { Unknown, Video, Audio, Image }

    /// <summary>One entry in the current playback queue.</summary>
    internal sealed class MediaItem
    {
        public int Id;
        public string Source;        // display source: file path, URL, or mpv path
        public string LoadTarget;    // what is passed to mpv (file path or resolved stream URL)
        public string Title;         // display title (file name or online title)
        public string Uploader;
        public string Url;           // original page URL for online media
        public bool IsOnline;
        public bool NeedsResolve;    // online item that must be resolved via yt-dlp before each open
        public string AudioUrl;      // secondary audio stream for split online media
        public Dictionary<string, string> HttpHeaders; // headers for streaming
        public MediaKind Kind;
        public double DurationHint;
        public long AddedTicks = DateTime.Now.Ticks;

        public string SourceLabel
        {
            get
            {
                if (IsOnline && !string.IsNullOrEmpty(Url))
                {
                    try { return new Uri(Url).Host.Replace("www.", ""); } catch { return "Онлайн"; }
                }
                try { return System.IO.Path.GetDirectoryName(Source) ?? ""; } catch { return ""; }
            }
        }
    }
}
