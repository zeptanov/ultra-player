using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Ultra.Core
{
    internal sealed class MediaMeta
    {
        public string Title, Artist, Album;
        public int Year;
        public byte[] Cover;       // raw image bytes
        public double Duration;    // seconds, 0 = unknown
        public bool FromTags;

        public string DisplayTitle
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(Title)) return Title.Trim();
                return null;
            }
        }
    }

    /// <summary>
    /// Dependency-free metadata reader: ID3v2 (MP3), FLAC/Vorbis comments, MP4/M4A ilst, Ogg (Opus/Vorbis).
    /// Runs on a background thread and never blocks playback.
    /// </summary>
    internal static class Metadata
    {
        public static bool IsAudioExtension(string ext)
        {
            switch ((ext ?? "").ToLowerInvariant())
            {
                case ".mp3": case ".flac": case ".wav": case ".m4a": case ".aac": case ".ogg": case ".oga": case ".opus":
                case ".wma": case ".ape": case ".mka": case ".aiff": case ".aif": case ".alac": case ".dsf": case ".dff": case ".mid": case ".midi":
                    return true;
            }
            return false;
        }

        public static bool IsImageExtension(string ext)
        {
            switch ((ext ?? "").ToLowerInvariant())
            {
                case ".jpg": case ".jpeg": case ".png": case ".bmp": case ".gif": case ".webp": case ".tif": case ".tiff": case ".ico": case ".jfif":
                    return true;
            }
            return false;
        }

        public static MediaKind KindOf(string path)
        {
            string ext = Path.GetExtension(path);
            if (IsAudioExtension(ext)) return MediaKind.Audio;
            if (IsImageExtension(ext)) return MediaKind.Image;
            return MediaKind.Video;
        }

        public static MediaMeta Read(string path)
        {
            var m = new MediaMeta();
            try
            {
                string ext = Path.GetExtension(path).ToLowerInvariant();
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 64 * 1024))
                {
                    switch (ext)
                    {
                        case ".mp3": ReadId3v2(fs, m); break;
                        case ".flac": ReadFlac(fs, m); break;
                        case ".m4a": case ".mp4": case ".m4v": case ".mov": case ".aac": ReadMp4(fs, m); break;
                        case ".ogg": case ".oga": case ".opus": ReadOgg(fs, m); break;
                        case ".wav": ReadWav(fs, m); break;
                    }
                    // ID3v2 may also be prepended to other formats (rare)
                    if (m.Title == null && m.Artist == null && m.Cover == null && ext != ".mp3" && ext != ".flac" && ext != ".ogg" && ext != ".opus")
                    {
                        fs.Position = 0;
                        if (ReadId3v2(fs, m) == 0) { /* nothing */ }
                    }
                }
            }
            catch { }
            if (m.Duration <= 0) m.Duration = TryDuration(path);
            if (m.Cover == null) m.Cover = FindExternalCover(path);
            return m;
        }

        // ---------- ID3v2 ----------
        private static int ReadId3v2(FileStream fs, MediaMeta m)
        {
            var hdr = new byte[10];
            if (fs.Read(hdr, 0, 10) < 10) return 0;
            if (hdr[0] != 'I' || hdr[1] != 'D' || hdr[2] != '3') return 0;
            int ver = hdr[3];
            int flags = hdr[5];
            int size = (hdr[6] << 21) | (hdr[7] << 14) | (hdr[8] << 7) | hdr[9];
            if (size <= 0 || size > 32 * 1024 * 1024) return 0;
            var data = new byte[size];
            int read = 0;
            while (read < size) { int n = fs.Read(data, read, size - read); if (n <= 0) break; read += n; }
            int pos = 0;
            if ((flags & 0x40) != 0 && ver >= 4 && pos + 4 <= read)
            {
                int ext = (data[pos] << 21) | (data[pos + 1] << 14) | (data[pos + 2] << 7) | data[pos + 3];
                pos += 4 + ext;
            }
            while (pos + 10 <= read)
            {
                string id = Encoding.ASCII.GetString(data, pos, 4);
                if (id[0] == '\0') break;
                int frameSize;
                if (ver >= 4) frameSize = (data[pos + 4] << 21) | (data[pos + 5] << 14) | (data[pos + 6] << 7) | data[pos + 7];
                else frameSize = (data[pos + 4] << 24) | (data[pos + 5] << 16) | (data[pos + 6] << 8) | data[pos + 7];
                if (frameSize <= 0 || pos + 10 + frameSize > read) break;
                int fstart = pos + 10;
                switch (id)
                {
                    case "TIT2": if (m.Title == null) m.Title = DecodeId3Text(data, fstart, frameSize); break;
                    case "TPE1": if (m.Artist == null) m.Artist = DecodeId3Text(data, fstart, frameSize); break;
                    case "TALB": if (m.Album == null) m.Album = DecodeId3Text(data, fstart, frameSize); break;
                    case "TYER": case "TDRC": if (m.Year == 0 && int.TryParse(SafeSlice(DecodeId3Text(data, fstart, frameSize), 0, 4), out var y)) m.Year = y; break;
                    case "APIC": if (m.Cover == null) m.Cover = DecodeApic(data, fstart, frameSize); break;
                }
                pos = fstart + frameSize;
            }
            m.FromTags = m.Title != null || m.Artist != null;
            return 1;
        }

        private static string SafeSlice(string s, int start, int len)
        {
            if (string.IsNullOrEmpty(s) || start >= s.Length) return "";
            return s.Substring(start, Math.Min(len, s.Length - start));
        }

        private static string DecodeId3Text(byte[] data, int start, int len)
        {
            if (len < 1) return null;
            byte enc = data[start];
            return DecodeText(data, start + 1, len - 1, enc);
        }

        private static string DecodeText(byte[] data, int start, int len, byte enc)
        {
            if (len <= 0) return null;
            if (start + len > data.Length) len = data.Length - start;
            string s;
            switch (enc)
            {
                case 0: s = Encoding.GetEncoding(1251).GetString(data, start, len); break;
                case 1: s = Encoding.Unicode.GetString(data, start, len); break;
                case 2: s = Encoding.BigEndianUnicode.GetString(data, start, len); break;
                case 3: s = Encoding.UTF8.GetString(data, start, len); break;
                default: s = Encoding.UTF8.GetString(data, start, len); break;
            }
            return s.Trim('\0', ' ', '\r', '\n');
        }

        private static byte[] DecodeApic(byte[] data, int start, int len)
        {
            if (len < 4) return null;
            int end = start + len;
            byte enc = data[start];
            int p = start + 1;
            int mimeEnd = Array.IndexOf(data, (byte)0, p, end - p);
            if (mimeEnd < 0) return null;
            p = mimeEnd + 1;
            p++; // picture type
            if (enc == 1 || enc == 2)
            {
                while (p + 1 < end && !(data[p] == 0 && data[p + 1] == 0)) p += 2;
                p += 2;
            }
            else
            {
                while (p < end && data[p] != 0) p++;
                p++;
            }
            if (p >= end) return null;
            int imgLen = end - p;
            var img = new byte[imgLen];
            Buffer.BlockCopy(data, p, img, 0, imgLen);
            // Validate it can be decoded
            try { using (var ms = new MemoryStream(img)) using (var im = Image.FromStream(ms)) { } return img; } catch { return null; }
        }

        // ---------- FLAC ----------
        private static void ReadFlac(FileStream fs, MediaMeta m)
        {
            var hdr = new byte[4];
            if (fs.Read(hdr, 0, 4) < 4 || hdr[0] != 'f' || hdr[1] != 'L' || hdr[2] != 'a' || hdr[3] != 'C') return;
            bool first = true;
            while (true)
            {
                int b = fs.ReadByte();
                if (b < 0) break;
                bool last = (b & 0x80) != 0;
                int type = b & 0x7F;
                var lenb = new byte[3];
                if (fs.Read(lenb, 0, 3) < 3) break;
                int len = (lenb[0] << 16) | (lenb[1] << 8) | lenb[2];
                if (type == 0 && first && len >= 18 && len <= 64 * 1024)
                {
                    var si = new byte[len];
                    if (fs.Read(si, 0, len) == len)
                    {
                        int rate = (si[10] << 12) | (si[11] << 4) | (si[12] >> 4);
                        long total = ((long)(si[13] & 0x0F) << 32) | ((long)si[14] << 24) | ((long)si[15] << 16) | ((long)si[16] << 8) | si[17];
                        if (rate > 0) m.Duration = (double)total / rate;
                    }
                }
                else if (type == 4 && len <= 4 * 1024 * 1024)
                {
                    var blk = new byte[len];
                    if (fs.Read(blk, 0, len) == len) ParseVorbisComment(blk, m);
                }
                else if (type == 6 && len < 20 * 1024 * 1024)
                {
                    var pic = new byte[len];
                    if (fs.Read(pic, 0, len) == len && m.Cover == null) m.Cover = ParseFlacPicture(pic);
                }
                else fs.Seek(len, SeekOrigin.Current);
                first = false;
                if (last) break;
            }
            m.FromTags = m.Title != null || m.Artist != null;
        }

        private static void ParseVorbisComment(byte[] b, MediaMeta m)
        {
            int p = 0;
            int vlen = BitConverter.ToInt32(b, p); p += 4;
            if (vlen < 0 || vlen > 4096) return;
            p += vlen;
            int count = BitConverter.ToInt32(b, p); p += 4;
            for (int i = 0; i < count && p + 4 <= b.Length; i++)
            {
                int len = BitConverter.ToInt32(b, p); p += 4;
                if (len < 0 || p + len > b.Length) break;
                string s = Encoding.UTF8.GetString(b, p, len);
                p += len;
                int eq = s.IndexOf('=');
                if (eq <= 0) continue;
                string key = s.Substring(0, eq).ToUpperInvariant(), val = s.Substring(eq + 1).Trim();
                switch (key)
                {
                    case "TITLE": if (string.IsNullOrEmpty(val) == false && m.Title == null) m.Title = val; break;
                    case "ARTIST": if (m.Artist == null) m.Artist = val; break;
                    case "ALBUM": if (m.Album == null) m.Album = val; break;
                    case "DATE": case "YEAR": if (m.Year == 0 && int.TryParse(SafeSlice(val, 0, 4), out var y)) m.Year = y; break;
                }
            }
        }

        private static byte[] ParseFlacPicture(byte[] b)
        {
            try
            {
                int p = 4; // picture type
                int mlen = BitConverter.ToInt32(b, p); p += 4 + mlen;
                int dlen = BitConverter.ToInt32(b, p); p += 4 + dlen;
                p += 16;
                int dl = BitConverter.ToInt32(b, p); p += 4;
                if (dl <= 0 || p + dl > b.Length) return null;
                var img = new byte[dl];
                Buffer.BlockCopy(b, p, img, 0, dl);
                using (var ms = new MemoryStream(img)) using (var im = Image.FromStream(ms)) { }
                return img;
            }
            catch { return null; }
        }

        // ---------- MP4 / M4A ----------
        private static void ReadMp4(FileStream fs, MediaMeta m)
        {
            long len = fs.Length;
            fs.Position = 0;
            bool found = false;
            while (fs.Position + 8 <= len)
            {
                long pos = fs.Position;
                var h = new byte[16];
                int r = fs.Read(h, 0, 16);
                if (r < 8) break;
                long size = ((long)h[0] << 24) | ((long)h[1] << 16) | ((long)h[2] << 8) | h[3];
                string type = Encoding.ASCII.GetString(h, 4, 4);
                int hdr = 8;
                if (size == 1) { size = ((long)h[8] << 56) | ((long)h[9] << 48) | ((long)h[10] << 40) | ((long)h[11] << 32) | ((long)h[12] << 24) | ((long)h[13] << 16) | ((long)h[14] << 8) | h[15]; hdr = 16; }
                else if (size == 0) size = len - pos;
                if (size < hdr) break;
                if (type == "moov")
                {
                    WalkAtoms(fs, pos + hdr, pos + size, m, true);
                    found = true;
                    break;
                }
                fs.Position = pos + size;
            }
            if (found) m.FromTags = m.Title != null || m.Artist != null;
        }

        private static void WalkAtoms(FileStream fs, long start, long end, MediaMeta m, bool inMoov)
        {
            fs.Position = start;
            while (fs.Position + 8 <= end)
            {
                long pos = fs.Position;
                var h = new byte[8];
                if (fs.Read(h, 0, 8) < 8) break;
                long size = ((long)h[0] << 24) | ((long)h[1] << 16) | ((long)h[2] << 8) | h[3];
                string type = Encoding.ASCII.GetString(h, 4, 4);
                if (size < 8) break;
                long atomEnd = Math.Min(pos + size, end);
                if (type == "udta" || type == "meta")
                {
                    long childStart = pos + 8;
                    if (type == "meta") childStart += 4; // version/flags
                    WalkAtoms(fs, childStart, atomEnd, m, inMoov);
                }
                else if (type == "ilst")
                {
                    ReadIlst(fs, pos + 8, atomEnd, m);
                }
                fs.Position = atomEnd;
            }
        }

        private static void ReadIlst(FileStream fs, long start, long end, MediaMeta m)
        {
            fs.Position = start;
            while (fs.Position + 8 <= end)
            {
                long pos = fs.Position;
                var h = new byte[8];
                if (fs.Read(h, 0, 8) < 8) break;
                long size = ((long)h[0] << 24) | ((long)h[1] << 16) | ((long)h[2] << 8) | h[3];
                string key = Encoding.ASCII.GetString(h, 4, 4);
                if (size < 8 || size > 40 * 1024 * 1024) break;
                long atomEnd = Math.Min(pos + size, end);
                // children: data atom
                var dh = new byte[16];
                fs.Position = pos + 8;
                if (fs.Read(dh, 0, 16) == 16)
                {
                    long dsize = ((long)dh[0] << 24) | ((long)dh[1] << 16) | ((long)dh[2] << 8) | dh[3];
                    string dtype = Encoding.ASCII.GetString(dh, 4, 4);
                    int dataType = (dh[8] << 24) | (dh[9] << 16) | (dh[10] << 8) | dh[11];
                    int dlen = (int)Math.Min(dsize - 16, atomEnd - (pos + 24));
                    if (dtype == "data" && dlen > 0)
                    {
                        var buf = new byte[dlen];
                        fs.Position = pos + 24;
                        int rd = fs.Read(buf, 0, dlen);
                        if (key == "\u00A9nam" && m.Title == null) m.Title = Encoding.UTF8.GetString(buf, 0, rd).Trim('\0');
                        else if (key == "\u00A9ART" && m.Artist == null) m.Artist = Encoding.UTF8.GetString(buf, 0, rd).Trim('\0');
                        else if (key == "\u00A9alb" && m.Album == null) m.Album = Encoding.UTF8.GetString(buf, 0, rd).Trim('\0');
                        else if (key == "\u00A9day" && m.Year == 0) { int.TryParse(SafeSlice(Encoding.UTF8.GetString(buf, 0, rd), 0, 4), out var y); m.Year = y; }
                        else if (key == "covr" && m.Cover == null)
                        {
                            var img = new byte[rd];
                            Buffer.BlockCopy(buf, 0, img, 0, rd);
                            try { using (var ms = new MemoryStream(img)) using (var im = Image.FromStream(ms)) { m.Cover = img; } } catch { }
                        }
                    }
                }
                fs.Position = atomEnd;
            }
        }

        // ---------- Ogg (opus/vorbis comment) ----------
        private static void ReadOgg(FileStream fs, MediaMeta m)
        {
            var buf = new byte[64 * 1024];
            int read = fs.Read(buf, 0, buf.Length);
            int idx = IndexOf(buf, read, Encoding.ASCII.GetBytes("OpusTags"));
            if (idx < 0) idx = IndexOf(buf, read, Encoding.ASCII.GetBytes("\u0003vorbis"));
            if (idx < 0) return;
            int p = idx + 8;
            if (p + 4 > read) return;
            int vlen = BitConverter.ToInt32(buf, p); p += 4;
            if (vlen < 0 || vlen > 4096 || p + vlen > read) return;
            p += vlen;
            if (p + 4 > read) return;
            int count = BitConverter.ToInt32(buf, p); p += 4;
            for (int i = 0; i < count && p + 4 <= read; i++)
            {
                int len = BitConverter.ToInt32(buf, p); p += 4;
                if (len < 0 || p + len > read) break;
                string s = Encoding.UTF8.GetString(buf, p, len); p += len;
                int eq = s.IndexOf('=');
                if (eq <= 0) continue;
                string key = s.Substring(0, eq).ToUpperInvariant(), val = s.Substring(eq + 1).Trim();
                if (key == "TITLE" && m.Title == null) m.Title = val;
                else if (key == "ARTIST" && m.Artist == null) m.Artist = val;
                else if (key == "ALBUM" && m.Album == null) m.Album = val;
                else if (key == "DATE" && m.Year == 0) int.TryParse(SafeSlice(val, 0, 4), out m.Year);
            }
            m.FromTags = m.Title != null || m.Artist != null;
        }

        private static int IndexOf(byte[] hay, int hayLen, byte[] needle)
        {
            if (needle == null || needle.Length == 0) return -1;
            for (int i = 0; i <= hayLen - needle.Length; i++)
            {
                bool match = true;
                for (int j = 0; j < needle.Length; j++)
                {
                    if (hay[i + j] != needle[j]) { match = false; break; }
                }
                if (match) return i;
            }
            return -1;
        }

        // ---------- WAV ----------
        private static void ReadWav(FileStream fs, MediaMeta m)
        {
            var hdr = new byte[12];
            if (fs.Read(hdr, 0, 12) < 12 || hdr[0] != 'R' || hdr[1] != 'I' || hdr[2] != 'F' || hdr[3] != 'F') return;
            long len = fs.Length;
            while (fs.Position + 8 <= len)
            {
                var h = new byte[8];
                if (fs.Read(h, 0, 8) < 8) break;
                string type = Encoding.ASCII.GetString(h, 0, 4);
                int size = BitConverter.ToInt32(h, 4);
                if (size < 0) break; // malformed/streamed chunk size: stop instead of seeking backwards
                if (type == "fmt " && size >= 16)
                {
                    // Only the byteRate field (offset 8..11) is needed: never allocate the whole chunk.
                    int want = Math.Min(size, 64);
                    var f = new byte[want];
                    int got = 0;
                    while (got < want) { int n = fs.Read(f, got, want - got); if (n <= 0) break; got += n; }
                    if (got >= 12)
                    {
                        int byteRate = BitConverter.ToInt32(f, 8);
                        if (byteRate > 0) m.Duration = (len - 44) / (double)byteRate;
                    }
                    long rest = (long)size - got;
                    if (rest > 0) fs.Position += rest;
                }
                else if (type == "LIST")
                {
                    int cap = Math.Min(size, 1 << 20);
                    var l = new byte[cap];
                    int got = 0;
                    while (got < cap) { int n = fs.Read(l, got, cap - got); if (n <= 0) break; got += n; }
                    if (got < cap) { Array.Resize(ref l, got); }
                    ParseInfoList(l, m);
                    long rest = (long)size - got;
                    if (rest > 0) fs.Position += rest;
                }
                else fs.Position += size;
                if ((size & 1) == 1) fs.Position++;
            }
        }

        private static void ParseInfoList(byte[] l, MediaMeta m)
        {
            if (l.Length < 12) return;
            int p = 12;
            while (p + 8 <= l.Length)
            {
                string id = Encoding.ASCII.GetString(l, p, 4);
                int size = BitConverter.ToInt32(l, p + 4);
                p += 8;
                if (size < 0 || p + size > l.Length) break;
                string val = Encoding.UTF8.GetString(l, p, size).Trim('\0');
                if (id == "INAM" && m.Title == null) m.Title = val;
                else if (id == "IART" && m.Artist == null) m.Artist = val;
                else if (id == "IPRD" && m.Album == null) m.Album = val;
                p += size + (size & 1);
            }
        }

        // ---------- Duration without full parse (MP3) ----------
        private static double TryDuration(string path)
        {
            try
            {
                string ext = Path.GetExtension(path).ToLowerInvariant();
                if (ext == ".mp3")
                {
                    using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    {
                        // Skip ID3
                        var h = new byte[10];
                        fs.Read(h, 0, 10);
                        if (h[0] == 'I' && h[1] == 'D' && h[2] == '3') { int sz = (h[6] << 21) | (h[7] << 14) | (h[8] << 7) | h[9]; fs.Position = 10 + sz; }
                        var f = new byte[4];
                        fs.Read(f, 0, 4);
                        if (f[0] == 0xFF && (f[1] & 0xE0) == 0xE0)
                        {
                            int ver = (f[1] >> 3) & 3;
                            int layer = (f[1] >> 1) & 3;
                            int brIdx = (f[2] >> 4) & 0xF;
                            int srIdx = (f[2] >> 2) & 3;
                            int[] brV1L3 = { 0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 0 };
                            int[] brV2L3 = { 0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160, 0 };
                            int[] sr = { 44100, 48000, 32000 };
                            int kbps = layer == 1 ? (ver == 3 ? brV1L3[brIdx] : brV2L3[brIdx]) : 128;
                            int rate = sr[srIdx]; if (ver == 2) rate /= 2; else if (ver == 0) rate /= 4;
                            if (kbps > 0 && rate > 0)
                            {
                                long dataLen = fs.Length - fs.Position;
                                return dataLen * 8.0 / (kbps * 1000.0);
                            }
                        }
                    }
                }
                else if (ext == ".m4a" || ext == ".mp4" || ext == ".mov" || ext == ".m4v")
                {
                    using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        return ReadMp4Duration(fs);
                }
            }
            catch { }
            return 0;
        }

        private static double ReadMp4Duration(FileStream fs)
        {
            // Look for moov/mvhd
            long len = fs.Length;
            long pos = 0;
            var h = new byte[16];
            while (pos + 8 <= len)
            {
                fs.Position = pos;
                if (fs.Read(h, 0, 16) < 8) break;
                long size = ((long)h[0] << 24) | ((long)h[1] << 16) | ((long)h[2] << 8) | h[3];
                string type = Encoding.ASCII.GetString(h, 4, 4);
                int hdr = 8;
                if (size == 1) { size = ((long)h[8] << 56) | ((long)h[9] << 48) | ((long)h[10] << 40) | ((long)h[11] << 32) | ((long)h[12] << 24) | ((long)h[13] << 16) | ((long)h[14] << 8) | h[15]; hdr = 16; }
                else if (size == 0) size = len - pos;
                if (size < hdr) break;
                if (type == "moov")
                {
                    long end = Math.Min(pos + size, len);
                    long p = pos + hdr;
                    while (p + 8 <= end)
                    {
                        fs.Position = p;
                        fs.Read(h, 0, 8);
                        long asz = ((long)h[0] << 24) | ((long)h[1] << 16) | ((long)h[2] << 8) | h[3];
                        string at = Encoding.ASCII.GetString(h, 4, 4);
                        if (at == "mvhd" && asz >= 32)
                        {
                            var m = new byte[Math.Min(asz - 8, 64)];
                            fs.Read(m, 0, m.Length);
                            int version = m[0];
                            if (version == 1 && m.Length >= 32)
                            {
                                long timescale = ReadU32(m, 20);
                                long dur = ReadU64(m, 24);
                                return timescale > 0 ? (double)dur / timescale : 0;
                            }
                            else if (version == 0 && m.Length >= 20)
                            {
                                long timescale = ReadU32(m, 12);
                                long dur = ReadU32(m, 16);
                                return timescale > 0 ? (double)dur / timescale : 0;
                            }
                        }
                        if (asz < 8) break;
                        p += asz;
                    }
                    break;
                }
                pos += size;
            }
            return 0;
        }

        private static long ReadU32(byte[] b, int o) => ((long)b[o] << 24) | ((long)b[o + 1] << 16) | ((long)b[o + 2] << 8) | b[o + 3];
        private static long ReadU64(byte[] b, int o) => (ReadU32(b, o) << 32) | (uint)ReadU32(b, o + 4);

        // ---------- External cover ----------
        private static byte[] FindExternalCover(string mediaPath)
        {
            try
            {
                string dir = Path.GetDirectoryName(mediaPath);
                if (string.IsNullOrEmpty(dir)) return null;
                string baseName = Path.GetFileNameWithoutExtension(mediaPath);
                string[] names = { "cover", "folder", "front", "album", baseName };
                string[] exts = { ".jpg", ".jpeg", ".png" };
                foreach (var n in names)
                    foreach (var e in exts)
                    {
                        string f = Path.Combine(dir, n + e);
                        if (File.Exists(f))
                        {
                            var info = new FileInfo(f);
                            if (info.Length > 12 * 1024 * 1024) continue;
                            var bytes = File.ReadAllBytes(f);
                            using (var ms = new MemoryStream(bytes)) using (var im = Image.FromStream(ms)) { return bytes; }
                        }
                    }
            }
            catch { }
            return null;
        }

        public static Bitmap DecodeCover(byte[] bytes, int maxSize)
        {
            if (bytes == null || bytes.Length == 0) return null;
            try
            {
                using (var ms = new MemoryStream(bytes))
                using (var im = Image.FromStream(ms))
                {
                    int w = im.Width, h = im.Height;
                    double scale = Math.Min(1.0, (double)maxSize / Math.Max(w, h));
                    int nw = Math.Max(1, (int)(w * scale)), nh = Math.Max(1, (int)(h * scale));
                    var bmp = new Bitmap(nw, nh, PixelFormat.Format32bppPArgb);
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                        g.DrawImage(im, 0, 0, nw, nh);
                    }
                    return bmp;
                }
            }
            catch { return null; }
        }
    }
}
