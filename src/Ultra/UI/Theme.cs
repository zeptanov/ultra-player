using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using Ultra.Core;

namespace Ultra.UI
{
    /// <summary>Unified design tokens: palette per theme/accent, metrics, typography and vector icons.</summary>
    internal sealed class Theme
    {
        public string Name;
        public bool Dark;
        // Surfaces
        public Color Bg, Surface, SurfaceHi, SurfaceHi2, Border, BorderStrong, Veil;
        // Text
        public Color Text, Text2, Text3;
        // Semantic
        public Color Accent, OnAccent, AccentHover, AccentSoft, Error, Warning, Ok, Info;
        // Media
        public Color VideoBg, TitleBar, TitleBarText, TitleBarText2, ControlBtnHover, ControlBtnClose;
        // Range
        public Color Track, TrackHover;
        // Style: false = Ultra (coloured accents), true = «Строфы» (monochrome, Golos Text + JetBrains Mono)
        public bool Strofy;

        public static Theme Current { get; private set; }
        private Settings _settings;

        public static Theme Make(bool dark, string accentName, bool strofy = false)
        {
            var t = new Theme { Name = dark ? "dark" : "light", Dark = dark };
            if (strofy)
            {
                // Палитра «Строфы» (HolychordsParser): canvas / surface / line / ink / inkSoft / inkFaint / hover.
                t.Strofy = true;
                if (dark)
                {
                    t.Bg = Color.FromArgb(0x0D, 0x0D, 0x0D);
                    t.Surface = Color.FromArgb(0x17, 0x17, 0x17);
                    t.SurfaceHi = Color.FromArgb(0x1F, 0x1F, 0x1F);
                    t.SurfaceHi2 = Color.FromArgb(0x27, 0x27, 0x27);
                    t.Border = Color.FromArgb(0x2A, 0x2A, 0x2A);
                    t.BorderStrong = Color.FromArgb(0x3C, 0x3C, 0x3C);
                    t.Veil = Color.FromArgb(0xE0, 0x0D, 0x0D, 0x0D);
                    t.Text = Color.FromArgb(0xF2, 0xF2, 0xF2);
                    t.Text2 = Color.FromArgb(0xA8, 0xA8, 0xA8);
                    t.Text3 = Color.FromArgb(0x6E, 0x6E, 0x6E);
                    t.Error = Color.FromArgb(0xF2, 0xF2, 0xF2);
                    t.Warning = t.Text2;
                    t.Ok = t.Text;
                    t.Info = t.Text2;
                    t.VideoBg = Color.FromArgb(0x0A, 0x0A, 0x0A);
                    t.TitleBar = t.Bg;
                    t.TitleBarText = t.Text;
                    t.TitleBarText2 = t.Text2;
                    t.ControlBtnHover = t.SurfaceHi;
                    t.ControlBtnClose = Color.FromArgb(0xFF, 0x5F, 0x57);
                    t.Track = Color.FromArgb(0x2A, 0x2A, 0x2A);
                    t.TrackHover = Color.FromArgb(0x3C, 0x3C, 0x3C);
                    t.Accent = t.Text;
                    t.OnAccent = t.Bg;
                    t.AccentHover = Color.FromArgb(0xD9, 0xD9, 0xD9);
                    t.AccentSoft = t.SurfaceHi;
                }
                else
                {
                    t.Bg = Color.FromArgb(0xFF, 0xFF, 0xFF);
                    t.Surface = Color.FromArgb(0xF5, 0xF5, 0xF5);
                    t.SurfaceHi = Color.FromArgb(0xEF, 0xEF, 0xEF);
                    t.SurfaceHi2 = Color.FromArgb(0xE7, 0xE7, 0xE7);
                    t.Border = Color.FromArgb(0xE2, 0xE2, 0xE2);
                    t.BorderStrong = Color.FromArgb(0xCF, 0xCF, 0xCF);
                    t.Veil = Color.FromArgb(0xE0, 0xFF, 0xFF, 0xFF);
                    t.Text = Color.FromArgb(0x11, 0x11, 0x11);
                    t.Text2 = Color.FromArgb(0x5A, 0x5A, 0x5A);
                    t.Text3 = Color.FromArgb(0x9A, 0x9A, 0x9A);
                    t.Error = Color.FromArgb(0x11, 0x11, 0x11);
                    t.Warning = t.Text2;
                    t.Ok = t.Text;
                    t.Info = t.Text2;
                    t.VideoBg = Color.FromArgb(0x0A, 0x0A, 0x0A);
                    t.TitleBar = t.Bg;
                    t.TitleBarText = t.Text;
                    t.TitleBarText2 = t.Text2;
                    t.ControlBtnHover = t.SurfaceHi;
                    t.ControlBtnClose = Color.FromArgb(0xFF, 0x5F, 0x57);
                    t.Track = Color.FromArgb(0xE2, 0xE2, 0xE2);
                    t.TrackHover = Color.FromArgb(0xCF, 0xCF, 0xCF);
                    t.Accent = t.Text;
                    t.OnAccent = Color.White;
                    t.AccentHover = Color.FromArgb(0x2A, 0x2A, 0x2A);
                    t.AccentSoft = t.SurfaceHi;
                }
                return t;
            }
            Color accent, accentHover, accentSoft;
            switch (accentName)
            {
                case "teal": accent = Color.FromArgb(dark ? 0x2F : 0x0E, dark ? 0xC4 : 0x9A, dark ? 0xB8 : 0x86); accentHover = Color.FromArgb(dark ? 0x45 : 0x12, dark ? 0xD3 : 0xA8, dark ? 0xC8 : 0x94); accentSoft = dark ? Color.FromArgb(0x1D, 0x33, 0x31) : Color.FromArgb(0xE3, 0xF2, 0xEF); break;
                case "amber": accent = Color.FromArgb(dark ? 0xE8 : 0xB0, dark ? 0xA3 : 0x7A, dark ? 0x3A : 0x1A); accentHover = Color.FromArgb(dark ? 0xF2 : 0xC0, dark ? 0xB1 : 0x8A, dark ? 0x4C : 0x2A); accentSoft = dark ? Color.FromArgb(0x36, 0x2C, 0x1A) : Color.FromArgb(0xFA, 0xF0, 0xDC); break;
                case "rose": accent = Color.FromArgb(dark ? 0xe8 : 0xC2, dark ? 0x6a : 0x4a, dark ? 0x7c : 0x5a); accentHover = Color.FromArgb(dark ? 0xF2 : 0xD0, dark ? 0x7A : 0x5A, dark ? 0x8E : 0x6A); accentSoft = dark ? Color.FromArgb(0x36, 0x22, 0x2A) : Color.FromArgb(0xFA, 0xE8, 0xEE); break;
                default: accent = Color.FromArgb(dark ? 0x7F : 0x4B, dark ? 0x8C : 0x59, dark ? 0xFF : 0xE6); accentHover = Color.FromArgb(dark ? 0x92 : 0x5D, dark ? 0x9E : 0x6B, dark ? 0xFF : 0xF5); accentSoft = dark ? Color.FromArgb(0x26, 0x2B, 0x4A) : Color.FromArgb(0xEA, 0xEC, 0xFB); break;
            }
            t.Accent = accent; t.AccentHover = accentHover; t.AccentSoft = accentSoft;
            if (dark)
            {
                t.Bg = Color.FromArgb(0x11, 0x12, 0x15);
                t.Surface = Color.FromArgb(0x18, 0x1A, 0x1E);
                t.SurfaceHi = Color.FromArgb(0x21, 0x24, 0x29);
                t.SurfaceHi2 = Color.FromArgb(0x2A, 0x2E, 0x35);
                t.Border = Color.FromArgb(0x2A, 0x2E, 0x34);
                t.BorderStrong = Color.FromArgb(0x3E, 0x43, 0x4C);
                t.Veil = Color.FromArgb(0xD9, 0x0B, 0x0C, 0x0F);
                t.Text = Color.FromArgb(0xEE, 0xF0, 0xF4);
                t.Text2 = Color.FromArgb(0xA4, 0xAA, 0xB5);
                t.Text3 = Color.FromArgb(0x70, 0x77, 0x83);
                t.Error = Color.FromArgb(0xF2, 0x6A, 0x6A);
                t.Warning = Color.FromArgb(0xE7, 0xB1, 0x4B);
                t.Ok = Color.FromArgb(0x5F, 0xC2, 0x8C);
                t.Info = Color.FromArgb(0x6F, 0xA8, 0xF0);
                t.VideoBg = Color.FromArgb(0x0A, 0x0A, 0x0C);
                t.TitleBar = Color.FromArgb(0x13, 0x14, 0x18);
                t.TitleBarText = t.Text;
                t.TitleBarText2 = t.Text2;
                t.ControlBtnHover = Color.FromArgb(0x24, 0x27, 0x2D);
                t.ControlBtnClose = Color.FromArgb(0xC4, 0x2B, 0x1C);
                t.Track = Color.FromArgb(0x36, 0x3A, 0x42);
                t.TrackHover = Color.FromArgb(0x4A, 0x4F, 0x59);
            }
            else
            {
                t.Bg = Color.FromArgb(0xF5, 0xF5, 0xF7);
                t.Surface = Color.FromArgb(0xFF, 0xFF, 0xFF);
                t.SurfaceHi = Color.FromArgb(0xEE, 0xEF, 0xF2);
                t.SurfaceHi2 = Color.FromArgb(0xE4, 0xE6, 0xEA);
                t.Border = Color.FromArgb(0xDD, 0xE0, 0xE4);
                t.BorderStrong = Color.FromArgb(0xC4, 0xC9, 0xD0);
                t.Veil = Color.FromArgb(0xE6, 0xF2, 0xF3, 0xF5);
                t.Text = Color.FromArgb(0x18, 0x1A, 0x1E);
                t.Text2 = Color.FromArgb(0x5C, 0x63, 0x6E);
                t.Text3 = Color.FromArgb(0x8C, 0x93, 0x9E);
                t.Error = Color.FromArgb(0xC5, 0x3A, 0x3A);
                t.Warning = Color.FromArgb(0xB0, 0x7A, 0x14);
                t.Ok = Color.FromArgb(0x2E, 0x8A, 0x5A);
                t.Info = Color.FromArgb(0x2F, 0x6F, 0xC4);
                t.VideoBg = Color.FromArgb(0x0E, 0x0E, 0x10);
                t.TitleBar = Color.FromArgb(0xFA, 0xFA, 0xFB);
                t.TitleBarText = t.Text;
                t.TitleBarText2 = t.Text2;
                t.ControlBtnHover = Color.FromArgb(0xE8, 0xEA, 0xED);
                t.ControlBtnClose = Color.FromArgb(0xC4, 0x2B, 0x1C);
                t.Track = Color.FromArgb(0xD2, 0xD5, 0xDB);
                t.TrackHover = Color.FromArgb(0xB9, 0xBE, 0xC7);
            }
            t.OnAccent = Color.White;
            return t;
        }

        public static void Apply(Settings s)
        {
            Current = Make(s.Theme != "light", s.Accent, s.Style == "strofy");
            _owner = s;
            Ui.ResetCaches();
        }

        private static Settings _owner;
    }

    /// <summary>DPR-aware drawing helpers and UI constants.</summary>
    internal static class Ui
    {
        public const string FontFamily = "Segoe UI";
        public const string StrofySans = "Golos Text";
        public const string StrofyMono = "JetBrains Mono";
        public static float Scale = 1f;
        public static bool Strofy => Theme.Current != null && Theme.Current.Strofy;
        public static event Action DpiChanged;
        public static void SetDpi(float dpi) { if (Math.Abs(dpi - Scale) > 0.001f) { Scale = dpi; ResetCaches(); DpiChanged?.Invoke(); } }
        public static int P(float dp) => (int)Math.Round(dp * Scale);
        public static float Pf(float dp) => dp * Scale;
        public static int TitleH => P(Strofy ? 48 : 36);
        public static int Pad => P(20);
        public static int Gap => P(8);

        // Cached GDI+ resources. Never dispose fonts/brushes/pens obtained from these helpers:
        // they are shared for the whole lifetime of the process (cleared only on DPI change).
        private static readonly System.Collections.Generic.Dictionary<long, Font> FontCache = new System.Collections.Generic.Dictionary<long, Font>();
        private static readonly System.Collections.Generic.Dictionary<long, Font> MonoCache = new System.Collections.Generic.Dictionary<long, Font>();
        private static readonly System.Collections.Generic.Dictionary<int, SolidBrush> BrushCache = new System.Collections.Generic.Dictionary<int, SolidBrush>();
        private static readonly System.Collections.Generic.Dictionary<long, Pen> PenCache = new System.Collections.Generic.Dictionary<long, Pen>();

        // Embedded Golos Text + JetBrains Mono (OFL), used by the «Строфы» style.
        private static PrivateFontCollection _strofyPfc;
        private static FontFamily _strofySansFamily, _strofyMonoFamily;
        private static bool _strofyFontsTried;
        private static readonly object StrofyFontSync = new object();

        private static void EnsureStrofyFonts()
        {
            if (_strofyFontsTried) return;
            lock (StrofyFontSync)
            {
                if (_strofyFontsTried) return;
                _strofyFontsTried = true;
                try
                {
                    var pfc = new PrivateFontCollection();
                    var asm = Assembly.GetExecutingAssembly();
                    AddMemoryFont(pfc, asm, "Ultra.GolosText.ttf");
                    AddMemoryFont(pfc, asm, "Ultra.JetBrainsMono.ttf");
                    foreach (var f in pfc.Families)
                    {
                        if (f.Name == StrofySans) _strofySansFamily = f;
                        else if (f.Name == StrofyMono) _strofyMonoFamily = f;
                    }
                    _strofyPfc = pfc;
                }
                catch { /* fall back to Segoe UI / Consolas */ }
            }
        }

        private static void AddMemoryFont(PrivateFontCollection pfc, Assembly asm, string resource)
        {
            using (var s = asm.GetManifestResourceStream(resource))
            {
                if (s == null) return;
                var buf = new byte[s.Length];
                int off = 0, n;
                while ((n = s.Read(buf, off, buf.Length - off)) > 0) off += n;
                IntPtr ptr = Marshal.AllocHGlobal(buf.Length);
                Marshal.Copy(buf, 0, ptr, buf.Length);
                try { pfc.AddMemoryFont(ptr, buf.Length); } finally { Marshal.FreeHGlobal(ptr); }
            }
        }

        // Retired GDI+ objects: a control may still reference an old cached Font in its Font property
        // (e.g. an open dialog or popup) when a theme/DPI change clears the caches. Instead of leaking
        // them forever (or disposing them too early and crashing GDI+), keep a few generations and
        // dispose only the oldest ones, by which time all live controls have re-fetched new resources.
        private static readonly List<Tuple<DateTime, List<IDisposable>>> Retired = new List<Tuple<DateTime, List<IDisposable>>>();
        private const int RetiredGenerations = 2;
        private const double RetiredMinAgeSeconds = 30;

        public static void ResetCaches()
        {
            var old = new List<IDisposable>();
            lock (FontCache) { old.AddRange(FontCache.Values); FontCache.Clear(); }
            lock (MonoCache) { old.AddRange(MonoCache.Values); MonoCache.Clear(); }
            lock (BrushCache) { old.AddRange(BrushCache.Values); BrushCache.Clear(); }
            lock (PenCache) { old.AddRange(PenCache.Values); PenCache.Clear(); }
            old.AddRange(Ico.TakeCache());
            lock (Retired)
            {
                Retired.Add(Tuple.Create(DateTime.UtcNow, old));
                var now = DateTime.UtcNow;
                while (Retired.Count > 0 && Retired.Count > RetiredGenerations &&
                       (now - Retired[0].Item1).TotalSeconds >= RetiredMinAgeSeconds)
                {
                    var bucket = Retired[0].Item2;
                    Retired.RemoveAt(0);
                    foreach (var d in bucket) { try { d.Dispose(); } catch { } }
                }
                // Hard cap: never retain an unbounded number of generations even during rapid toggling.
                while (Retired.Count > 8)
                {
                    var bucket = Retired[0].Item2;
                    Retired.RemoveAt(0);
                    foreach (var d in bucket) { try { d.Dispose(); } catch { } }
                }
            }
        }

        /// <summary>Returns a cached font (px in DIPs). Do not dispose the returned object.
        /// In the «Строфы» style the sans family is Golos Text (bold maps to the SemiBold face).</summary>
        public static Font Font(float px, FontStyle style = FontStyle.Regular)
        {
            bool strofy = Strofy;
            long key = ((long)Math.Round(px * 100f) << 8) | (uint)style | (strofy ? (1L << 40) : 0L);
            lock (FontCache)
            {
                if (FontCache.TryGetValue(key, out var f)) return f;
                if (strofy)
                {
                    EnsureStrofyFonts();
                    if (_strofySansFamily != null)
                    {
                        try { f = new Font(_strofySansFamily, px * Scale, style, GraphicsUnit.Pixel); }
                        catch { f = new Font(_strofySansFamily, px * Scale, FontStyle.Regular, GraphicsUnit.Pixel); }
                    }
                }
                if (f == null) f = new Font(FontFamily, px * Scale, style, GraphicsUnit.Pixel);
                FontCache[key] = f;
                return f;
            }
        }

        /// <summary>Monospace font for technical captions (JetBrains Mono in the «Строфы» style, Consolas otherwise).</summary>
        public static Font Mono(float px, FontStyle style = FontStyle.Regular)
        {
            bool strofy = Strofy;
            long key = ((long)Math.Round(px * 100f) << 8) | (uint)style | (strofy ? (1L << 40) : 0L);
            lock (MonoCache)
            {
                if (MonoCache.TryGetValue(key, out var f)) return f;
                if (strofy)
                {
                    EnsureStrofyFonts();
                    if (_strofyMonoFamily != null)
                    {
                        try { f = new Font(_strofyMonoFamily, px * Scale, style, GraphicsUnit.Pixel); }
                        catch { f = new Font(_strofyMonoFamily, px * Scale, FontStyle.Regular, GraphicsUnit.Pixel); }
                    }
                }
                if (f == null) f = new Font("Consolas", px * Scale, style, GraphicsUnit.Pixel);
                MonoCache[key] = f;
                return f;
            }
        }

        public static SolidBrush Brush(Color c)
        {
            int key = c.ToArgb();
            lock (BrushCache)
            {
                if (BrushCache.TryGetValue(key, out var b)) return b;
                b = new SolidBrush(c);
                BrushCache[key] = b;
                return b;
            }
        }

        public static Pen Pen(Color c, float width)
        {
            long key = ((long)c.ToArgb() << 32) | (uint)BitConverter.ToInt32(BitConverter.GetBytes(width), 0);
            lock (PenCache)
            {
                if (PenCache.TryGetValue(key, out var p)) return p;
                p = new Pen(c, width);
                PenCache[key] = p;
                return p;
            }
        }
        public static readonly StringFormat SfLeft = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        public static readonly StringFormat SfCenter = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        public static readonly StringFormat SfRight = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        public static readonly StringFormat SfLeftTop = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Near, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        public static readonly StringFormat SfWrap = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Near, Trimming = StringTrimming.EllipsisCharacter };

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float max = Math.Min(r.Width, r.Height) / 2f;
            if (rad <= 0f || float.IsNaN(rad) || max <= 0f) { p.AddRectangle(r); return p; }
            if (rad > max) rad = max;           // full pill / circle is allowed (rad == h/2)
            float d = rad * 2f;
            if (d <= 0.01f) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void FillRound(Graphics g, Color c, RectangleF r, float rad)
        {
            using (var p = Round(r, rad)) g.FillPath(Brush(c), p);
        }

        public static void StrokeRound(Graphics g, Color c, RectangleF r, float rad, float width = 1f)
        {
            r.Inflate(-width / 2, -width / 2);
            using (var p = Round(r, rad)) g.DrawPath(Pen(c, width), p);
        }

        public static void HighQuality(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        }

        public static Color WithAlpha(Color c, int a) => Color.FromArgb(Math.Max(0, Math.Min(255, a)), c.R, c.G, c.B);
        public static Color DragOverColor(this Theme t) => t.Bg;
        public static Color Blend(Color a, Color b, float t)
        {
            t = Math.Max(0, Math.Min(1, t));
            return Color.FromArgb((int)(a.A + (b.A - a.A) * t), (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }

        public static void DrawText(Graphics g, string text, Font f, Color c, RectangleF r, StringFormat sf)
        {
            if (string.IsNullOrEmpty(text)) return;
            // GDI+ throws ArgumentException when the layout rectangle has a negative size
            // (e.g. a control repainted while collapsed/minimized): never pass one through.
            if (r.Width <= 0f || r.Height <= 0f) return;
            g.DrawString(text, f, Brush(c), r, sf);
        }

        public static Color ContrastColor(Color c)
        {
            double lum = (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255.0;
            return lum > 0.6 ? Color.FromArgb(0x1A, 0x1C, 0x20) : Color.White;
        }
    }

    /// <summary>Material Icons Round glyph font, embedded in the assembly.</summary>
    internal static class Ico
    {
        private static PrivateFontCollection _pfc;
        private static FontFamily _family;
        private static readonly object Sync = new object();
        private static readonly System.Collections.Generic.Dictionary<long, Font> FontCache = new System.Collections.Generic.Dictionary<long, Font>();
        private static readonly StringFormat SfCenter = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        private static readonly StringFormat SfLeft = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        private static readonly StringFormat SfRight = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };

        // Glyph codepoints (Material Icons, verified against the official codepoints list)
        public const string Play = "\uE037", Pause = "\uE034", Stop = "\uE047", Next = "\uE044", Prev = "\uE045", Replay = "\uE042";
        public const string Replay10 = "\uE059", Forward10 = "\uE056";
        public const string VolumeUp = "\uE050", VolumeDown = "\uE04D", VolumeMute = "\uE04E", VolumeOff = "\uE04F";
        public const string Fullscreen = "\uE5D0", FullscreenExit = "\uE5D1", MoreVert = "\uE5D4", Close = "\uE5CD", Check = "\uE5CA";
        public const string Minimize = "\uE931", Maximize = "\uE930", OpenInFull = "\uF1CE", FitScreen = "\uEA10";
        public const string Subtitles = "\uE048", SubtitlesOff = "\uEF72", ClosedCaption = "\uE01C", ClosedCaptionOff = "\uE996";
        public const string MusicNote = "\uE405", Audiotrack = "\uE3A1", Speed = "\uE9E4", SlowMotion = "\uE068", GraphicEq = "\uE1B8", EqualizerGlyph = "\uE01D";
        public const string Info = "\uE88E", Camera = "\uE412", Aspect = "\uE85B", Crop = "\uE3BE";
        public const string FolderOpen = "\uE2C8", Folder = "\uE2C7", Link = "\uE157", LinkOff = "\uE16F", OpenInNew = "\uE89E";
        public const string Settings = "\uE8B8", Tune = "\uE429", Palette = "\uE40A", DarkMode = "\uE51C", LightMode = "\uE518";
        public const string Shuffle = "\uE043", Repeat = "\uE040", RepeatOne = "\uE041", QueueMusic = "\uE03D", PlaylistPlay = "\uE05F", PlaylistAdd = "\uE03B", PlaylistRemove = "\uEB80", QueuePlayNext = "\uE066";
        public const string Movie = "\uE02C", Videocam = "\uE04B", Image = "\uE3F4", Album = "\uE019", LibraryMusic = "\uE030", VideoLibrary = "\uE04A", Photo = "\uE410";
        public const string ErrorOutline = "\uE001", CheckCircle = "\uE86C", Warning = "\uE002", HelpOutline = "\uE8FD";
        public const string Refresh = "\uE5D5", Delete = "\uE872", DeleteSweep = "\uE16C", Download = "\uF090", SystemUpdate = "\uE62A", SyncIcon = "\uE627";
        public const string PictureInPicture = "\uE8AA", PictureInPictureAlt = "\uE911", Keyboard = "\uE312", History = "\uE889", Article = "\uEF42";
        public const string InsertDriveFile = "\uE24D", Search = "\uE8B6", Star = "\uE838", Bookmark = "\uE866", Schedule = "\uE8B5", AccessTime = "\uE192", Timer = "\uE425", Save = "\uE161";
        public const string Restore = "\uE8B3", Undo = "\uE166", ArrowBack = "\uE5C4", ArrowForward = "\uE5C8", DragIndicator = "\uE945", Home = "\uE88A";
        public const string MinimizeIcon = "\uE931", ChevronRight = "\uE5CC", ChevronLeft = "\uE5CB", ExpandMore = "\uE5CF", ExpandLess = "\uE5CE", Add = "\uE145", Remove = "\uE15B";
        public const string Public = "\uE80B", Language = "\uE894", CloudOff = "\uE2C1", WifiOff = "\uE648", HighQuality = "\uE024", TextFields = "\uE262", Memory = "\uE322", Wallpaper = "\uE1BC", ZoomIn = "\uE8FF", ZoomOut = "\uE900";
        public const string PlayCircle = "\uE1C4", ReplayCircle = "\uE9D8";
        public const string PushPin = "\uF10D";
        public const string SkipPrevious = Prev, SkipNext = Next, PauseCircle = Pause, MoreHoriz = MoreVert, MinimizeGlyph = Minimize;
        private static void Ensure()
        {
            if (_family != null) return;
            lock (Sync)
            {
                if (_family != null) return;
                _pfc = new PrivateFontCollection();
                var asm = Assembly.GetExecutingAssembly();
                using (var s = asm.GetManifestResourceStream("Ultra.MaterialIconsRound-Regular.otf"))
                {
                    if (s == null) throw new InvalidOperationException("Font resource missing");
                    var buf = new byte[s.Length];
                    int off = 0, n;
                    while ((n = s.Read(buf, off, buf.Length - off)) > 0) off += n;
                    IntPtr ptr = Marshal.AllocHGlobal(buf.Length);
                    Marshal.Copy(buf, 0, ptr, buf.Length);
                    _pfc.AddMemoryFont(ptr, buf.Length);
                    Marshal.FreeHGlobal(ptr);
                }
                _family = _pfc.Families[0];
            }
        }

        /// <summary>Empties the glyph-font cache and hands the old fonts to Ui.ResetCaches for safe disposal.</summary>
        internal static List<Font> TakeCache()
        {
            lock (FontCache)
            {
                var old = new List<Font>(FontCache.Values);
                FontCache.Clear();
                return old;
            }
        }

        /// <summary>Returns a cached glyph font. Do not dispose the returned object.</summary>
        public static Font Get(float sizePx, FontStyle style = FontStyle.Regular)
        {
            long key = ((long)Math.Round(sizePx * 100f) << 8) | (uint)style;
            lock (FontCache)
            {
                if (FontCache.TryGetValue(key, out var f)) return f;
                Ensure();
                f = new Font(_family, sizePx * Ui.Scale, style, GraphicsUnit.Pixel);
                FontCache[key] = f;
                return f;
            }
        }

        public static void Draw(Graphics g, string glyph, Color color, float cx, float cy, float sizePx)
        {
            g.DrawString(glyph, Get(sizePx), Ui.Brush(color), new PointF(cx + 0.5f, cy + 0.5f), SfCenter);
        }

        public static void Draw(Graphics g, string glyph, Color color, RectangleF box, float sizePx, StringAlignment align = StringAlignment.Center)
        {
            if (box.Width <= 0f || box.Height <= 0f) return;
            var sf = align == StringAlignment.Near ? SfLeft : align == StringAlignment.Far ? SfRight : SfCenter;
            g.DrawString(glyph, Get(sizePx), Ui.Brush(color), box, sf);
        }
    }
}
