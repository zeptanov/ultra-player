using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Ultra.Core;
using Ultra.Screens;
using Ultra.UI;

namespace Ultra.Controls
{
    /// <summary>«Транскрибация»: language picker, progress while decoding/recognizing, result actions (save SRT/TXT, open cache).</summary>
    internal sealed class TranscribeDialog : DialogForm
    {
        public enum State { Input, Busy, Done, Error }
        public State CurrentState { get; private set; } = State.Input;

        private const int DialogWidth = 620;

        private readonly string _sourcePath;
        private TranscribeResult _result;
        private TranscribeJob _job;

        /// <summary>The background job this window is bound to (null in the input / cached-result states).</summary>
        public TranscribeJob BoundJob => _job;

        // common header
        private readonly Label _lblFile, _lblPath;

        // input state
        private readonly Label _lblSub, _lblLangTitle, _lblLangHint;
        private readonly DropdownButton _ddLang;
        private readonly ButtonEx _btnStart;

        // busy state
        private readonly Label _lblStage, _lblDetail, _lblBusyNote, _lblLiveTitle;
        private readonly System.Windows.Forms.Timer _marquee;
        private float _marqueePos;
        private int _busyBarY, _busyTextY;
        private string _busyStage = "", _busyDetail = "", _busyPreview = "";
        private int _busyPercent = -1, _busyWords;

        // done state
        private readonly Label _lblDoneTitle, _lblDoneInfo, _lblCache;
        private readonly PreviewBox _preview;
        private readonly ButtonEx _btnSaveFolder, _btnSaveTxt, _btnOpenCache, _btnDone;
        private readonly LinkEx _lnkRedo;

        // error state
        private readonly Label _lblError, _lblErrorHint;
        private readonly ButtonEx _btnRetry;

        // shared
        private readonly ButtonEx _btnCancel;

        public TranscribeDialog(MainForm main, string sourcePath, TranscribeJob job = null) : base(main, "Транскрибация", Ui.P(DialogWidth), Ui.P(300))
        {
            _sourcePath = sourcePath ?? "";
            var t = Theme.Current;

            _lblFile = MakeLabel(14.5f, t.Text, true);
            _lblFile.Text = Path.GetFileName(_sourcePath);
            _lblPath = MakeLabel(11.5f, t.Text3, false);
            _lblPath.Text = _sourcePath;
            _lblPath.AutoEllipsis = true;

            // ---- input ----
            _lblSub = MakeLabel(13f, t.Text2, false);
            _lblSub.Text = "Речь распознаётся локально с помощью TinyASR — файл никуда не отправляется. Готовая расшифровка сохранится в кеш Ultra в форматах SRT и TXT.";
            _lblLangTitle = MakeLabel(13.5f, t.Text, false);
            _lblLangTitle.Text = "Язык распознавания";
            _ddLang = new DropdownButton();
            _ddLang.Click += (s, e) => OpenLanguagePicker();
            _lblLangHint = MakeLabel(11.5f, t.Text3, false);
            _btnStart = new ButtonEx { Text = "Распознать", Primary = true, TextSize = 14f, Glyph = Ico.Play };
            _btnStart.Click += (s, e) => StartJob();

            // ---- busy ----
            _lblStage = MakeLabel(14.5f, t.Text, true);
            _lblStage.Text = "Подготовка…";
            _lblDetail = MakeLabel(12f, t.Text3, false);
            _lblDetail.AutoEllipsis = true;
            _lblBusyNote = MakeLabel(11.5f, t.Text3, false);
            _lblBusyNote.Text = "Распознавание идёт в фоне: окно можно закрыть, а видео — смотреть дальше. «Остановить» прервёт распознавание.";
            _lblLiveTitle = MakeLabel(12.5f, t.Text2, true);
            _lblLiveTitle.Text = "Распознанный текст";
            _marquee = new System.Windows.Forms.Timer { Interval = 30 };
            _marquee.Tick += (s, e) =>
            {
                if (!Visible || CurrentState != State.Busy || _busyPercent >= 0) { _marquee.Stop(); return; }
                _marqueePos += 0.025f; if (_marqueePos > 1f) _marqueePos = 0f;
                Invalidate();
            };

            // ---- done ----
            _lblDoneTitle = MakeLabel(15.5f, t.Text, true);
            _lblDoneTitle.Text = "Расшифровка готова";
            _lblDoneInfo = MakeLabel(12.5f, t.Text2, false);
            _preview = new PreviewBox();
            _preview.ApplyTheme();
            _lblCache = MakeLabel(11.5f, t.Text3, false);
            _lblCache.AutoEllipsis = true;
            _btnSaveFolder = new ButtonEx { Text = "Сохранить в папку…", Primary = true, TextSize = 13f, Glyph = Ico.FolderOpen };
            _btnSaveFolder.Click += (s, e) => SaveToFolder();
            _btnSaveTxt = new ButtonEx { Text = "Сохранить как TXT…", TextSize = 13f, Glyph = Ico.Save };
            _btnSaveTxt.Click += (s, e) => SaveTxtAs();
            _btnOpenCache = new ButtonEx { Text = "Открыть кеш", TextSize = 13f, Glyph = Ico.Folder };
            _btnOpenCache.Click += (s, e) => OpenCacheFolder();
            _btnDone = new ButtonEx { Text = "Готово", TextSize = 13f };
            _btnDone.Click += (s, e) => OnEscape();
            _lnkRedo = new LinkEx { Text = "Распознать заново" };
            _lnkRedo.Click += (s, e) => BackToInput();

            // ---- error ----
            _lblError = MakeLabel(13.5f, t.Error, true);
            _lblErrorHint = MakeLabel(12.5f, t.Text2, false);
            _btnRetry = new ButtonEx { Text = "Повторить", Primary = true, TextSize = 13f, Glyph = Ico.Refresh };
            _btnRetry.Click += (s, e) => StartJob();

            // ---- shared ----
            _btnCancel = new ButtonEx { Text = "Закрыть", TextSize = 13f };
            _btnCancel.Click += (s, e) => { if (CurrentState == State.Busy) StopJob(); else OnEscape(); };

            Controls.AddRange(new Control[]
            {
                _lblFile, _lblPath,
                _lblSub, _lblLangTitle, _ddLang, _lblLangHint, _btnStart,
                _lblStage, _lblDetail, _lblLiveTitle, _lblBusyNote,
                _lblDoneTitle, _lblDoneInfo, _preview, _lblCache, _btnSaveFolder, _btnSaveTxt, _btnOpenCache, _btnDone, _lnkRedo,
                _lblError, _lblErrorHint, _btnRetry,
                _btnCancel
            });

            RefreshLanguageUi();
            BtnClose.SendToBack();
            FinishLayout();

            if (job != null)
            {
                BindJob(job);
            }
            else
            {
                // Already transcribed earlier? Show the cached result right away.
                var cached = TinyAsr.FindCached(_sourcePath);
                if (cached != null) ShowDone(cached);
            }
        }

        private Label MakeLabel(float size, Color color, bool bold)
        {
            return new Label
            {
                AutoSize = false,
                BackColor = Color.Transparent,
                ForeColor = color,
                Font = Ui.Font(size, bold ? FontStyle.Bold : FontStyle.Regular),
                UseMnemonic = false
            };
        }

        private static int WrapH(string text, Font f, int width)
        {
            if (string.IsNullOrEmpty(text) || width <= 0) return 0;
            var sz = TextRenderer.MeasureText(text, f, new Size(width, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            return sz.Height;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (CurrentState == State.Input) _btnStart.Focus();
            else if (CurrentState == State.Done) _btnSaveFolder.Focus();
            else if (CurrentState == State.Busy && _btnCancel.Enabled) _btnCancel.Focus();
        }

        // ================= Language picker =================
        private void RefreshLanguageUi()
        {
            var s = Settings.Current;
            string code = s.TranscribeLang ?? "auto";
            string label;
            if (string.Equals(code, "auto", StringComparison.OrdinalIgnoreCase)) label = "Авто (определить)";
            else label = TinyAsr.DisplayName(code);
            _ddLang.SetText(label);
            bool needs;
            string hint = TinyAsr.DownloadHint(code, s.TranscribePara, out needs);
            if (needs) _lblLangHint.Text = hint;
            else _lblLangHint.Text = "Все нужные модели уже готовы (встроены в Ultra или загружены ранее) — распознавание начнётся сразу и пойдёт в фоне.";
            _lblLangHint.ForeColor = Theme.Current.Text3;
        }

        private void OpenLanguagePicker()
        {
            if (CurrentState == State.Busy) return;
            var items = new List<LanguagePickerPopup.Item>
            {
                new LanguagePickerPopup.Item { Code = "auto", Name = "Авто (определить)" },
                new LanguagePickerPopup.Item { Separator = true }
            };
            foreach (var l in TinyAsr.Languages)
                items.Add(new LanguagePickerPopup.Item { Code = l.Base, Name = l.Name });
            string current = Settings.Current.TranscribeLang ?? "auto";
            LanguagePickerPopup.Show(_ddLang, items, current, code =>
            {
                Settings.Current.TranscribeLang = code;
                try { Settings.Current.Save(); } catch { }
                RefreshLanguageUi();
                Relayout();
                if (CurrentState == State.Error) { CurrentState = State.Input; Relayout(); Invalidate(); }
            });
        }

        // ================= State switching =================
        private void BackToInput()
        {
            if (CurrentState == State.Busy) return;
            _job = null;
            CurrentState = State.Input;
            RefreshLanguageUi();
            Relayout();
            Invalidate();
            _btnStart.Focus();
        }

        /// <summary>Binds the window to a background job and shows its current state.</summary>
        private void BindJob(TranscribeJob job)
        {
            _job = job;
            if (job.Running)
            {
                CurrentState = State.Busy;
                _busyStage = job.Stage; _busyDetail = job.Detail; _busyPercent = job.Percent;
                _busyPreview = job.PreviewText ?? ""; _busyWords = job.Words;
                _lblStage.Text = _busyStage;
                _lblDetail.Text = _busyDetail;
                UpdateLivePreview();
                _btnCancel.Enabled = !job.CancelRequested;
                Relayout();
                Invalidate();
                if (Visible && _busyPercent < 0 && !_marquee.Enabled) _marquee.Start();
            }
            else
            {
                OnJobFinished(job);
            }
        }

        /// <summary>Called on the UI thread when the bound job reports progress.</summary>
        public void OnJobProgress(TranscribeJob job)
        {
            if (job == null || _job != job || CurrentState != State.Busy) return;
            SetProgress(job);
        }

        /// <summary>Called on the UI thread when the bound job has finished (result, error or cancellation).</summary>
        public void OnJobFinished(TranscribeJob job)
        {
            if (job == null || _job != job) return;
            _job = null;
            if (job.Cancelled)
            {
                if (CurrentState == State.Busy) ReturnToInputAfterCancel();
                return;
            }
            if (!string.IsNullOrEmpty(job.Error))
            {
                if (job.CancelRequested) { if (CurrentState == State.Busy) ReturnToInputAfterCancel(); return; }
                ShowError(job.Error);
                return;
            }
            if (job.Result != null) ShowDone(job.Result);
        }

        private void ShowDone(TranscribeResult res)
        {
            _result = res;
            CurrentState = State.Done;
            _busyPercent = -1;
            if (_marquee.Enabled) _marquee.Stop();

            var parts = new List<string>();
            if (!string.IsNullOrEmpty(res.LanguageName))
                parts.Add("Язык: " + res.LanguageName + (res.AutoDetected ? " · определён автоматически" : ""));
            if (res.AudioDuration > 0) parts.Add("аудио " + Fmt.Time(res.AudioDuration));
            if (res.WordCount > 0) parts.Add(res.WordCount + " " + WordCountWord(res.WordCount));
            if (res.Elapsed.TotalMilliseconds >= 1) parts.Add("за " + FormatElapsed(res.Elapsed));
            _lblDoneInfo.Text = parts.Count > 0 ? string.Join(" · ", parts.ToArray()) : "Сохранено в кеш Ultra";

            string text = res.PlainText ?? "";
            string preview = text;
            if (preview.Length > 1800)
            {
                preview = preview.Substring(0, 1800);
                int cut = preview.LastIndexOfAny(new[] { '\n', ' ' });
                if (cut > 1200) preview = preview.Substring(0, cut);
                preview = preview.TrimEnd() + " …";
            }
            _preview.SetText(preview, false, false);

            string cacheName = "";
            if (!string.IsNullOrEmpty(res.SrtPath)) cacheName = Path.GetFileName(res.SrtPath);
            if (!string.IsNullOrEmpty(res.TxtPath)) cacheName += (cacheName.Length > 0 ? " · " : "") + Path.GetFileName(res.TxtPath);
            _lblCache.Text = string.IsNullOrEmpty(cacheName)
                ? "Сохранено в кеш Ultra"
                : "Сохранено в кеш Ultra: " + cacheName;

            Relayout();
            Invalidate();
            _btnSaveFolder.Focus();
        }

        private void ShowError(string message)
        {
            CurrentState = State.Error;
            _busyPercent = -1;
            if (_marquee.Enabled) _marquee.Stop();
            string msg = string.IsNullOrEmpty(message) ? "Неизвестная ошибка" : message;
            _lblError.Text = "Не удалось распознать речь";
            _lblErrorHint.Text = msg + "\n\n" + ErrorHint(msg);
            Relayout();
            Invalidate();
            _btnRetry.Focus();
        }

        private static string ErrorHint(string msg)
        {
            if (msg.IndexOf("аудиодорож", StringComparison.OrdinalIgnoreCase) >= 0 || msg.IndexOf("декодировать аудио", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Похоже, в этом файле нет звуковой дорожки или она повреждена.";
            if (msg.IndexOf("сети", StringComparison.OrdinalIgnoreCase) >= 0 || msg.IndexOf("загрузить", StringComparison.OrdinalIgnoreCase) >= 0 || msg.IndexOf("время ожидания", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Проверьте подключение к интернету и попробуйте ещё раз — уже загруженные модели сохранятся.";
            if (msg.IndexOf("Речь не распознана", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Попробуйте выбрать язык вручную. Если речи в записи нет, субтитры не создадутся.";
            return "Попробуйте выбрать язык вручную. Если ошибка повторится, проверьте файл в другом проигрывателе.";
        }

        private static string WordCountWord(int n)
        {
            int m100 = n % 100, m10 = n % 10;
            if (m100 >= 11 && m100 <= 14) return "слов";
            if (m10 == 1) return "слово";
            if (m10 >= 2 && m10 <= 4) return "слова";
            return "слов";
        }

        private static string FormatElapsed(TimeSpan ts)
        {
            if (ts.TotalMinutes >= 1)
            {
                int min = (int)ts.TotalMinutes;
                int sec = ts.Seconds;
                return sec > 0 ? min + " мин " + sec + " с" : min + " мин";
            }
            if (ts.TotalSeconds >= 1) return ts.TotalSeconds.ToString("0.0", System.Globalization.CultureInfo.CurrentCulture) + " с";
            return Math.Max(1, (int)ts.TotalMilliseconds) + " мс";
        }

        // ================= Job control =================
        private void StartJob()
        {
            if (CurrentState == State.Busy) return;
            if (string.IsNullOrEmpty(_sourcePath) || !File.Exists(_sourcePath))
            {
                ShowError("Файл не найден: возможно, он был перемещён или удалён. Откройте файл заново и повторите попытку.");
                return;
            }
            if (!TinyAsr.IsAvailable)
            {
                ShowError("Компонент распознавания недоступен: не найден файл tinyasr.dll рядом с Ultra.exe или его версия несовместима. Переустановите приложение.");
                return;
            }
            if (!TinyAsr.IsLocalSource(_sourcePath))
            {
                ShowError("Транскрибация доступна только для локальных файлов: онлайн-ссылки сначала нужно скачать или открыть как локальный файл.");
                return;
            }

            string lang = Settings.Current.TranscribeLang ?? "auto";
            bool para = Settings.Current.TranscribePara;
            var job = Main.StartTranscribeJob(_sourcePath, lang, para);
            if (job == null)
            {
                job = Main.RunningTranscribeJob;
                if (job == null) { ShowError("Не удалось запустить распознавание. Попробуйте ещё раз."); return; }
            }
            BindJob(job);
            if (job.Running) _btnCancel.Focus();
        }

        private void ReturnToInputAfterCancel()
        {
            if (IsDisposed) return;
            _job = null;
            CurrentState = State.Input;
            _btnCancel.Enabled = true;
            RefreshLanguageUi();
            Relayout();
            Invalidate();
            _btnStart.Focus();
        }

        /// <summary>«Остановить» in the busy state: cancels the background job (closing the window keeps it running).</summary>
        private void StopJob()
        {
            if (CurrentState != State.Busy) return;
            var job = _job;
            if (job == null) return;
            if (!job.CancelRequested)
            {
                Main.CancelTranscribeJob();
                _busyStage = "Отмена…"; _busyPercent = -1;
                _lblStage.Text = _busyStage;
                _lblDetail.Text = "Останавливаем распознавание…";
                _btnCancel.Enabled = false;
                if (!_marquee.Enabled && Visible) _marquee.Start();
                Invalidate();
            }
        }

        private void SetProgress(TranscribeJob job)
        {
            if (CurrentState != State.Busy) return;
            _busyStage = string.IsNullOrEmpty(job.Stage) ? "Подготовка…" : job.Stage;
            _busyDetail = job.Detail ?? "";
            _busyPercent = job.Percent;
            _busyWords = job.Words;
            _lblStage.Text = _busyStage;
            _lblDetail.Text = _busyDetail;
            if (!string.IsNullOrEmpty(job.PreviewText) && job.PreviewText != _busyPreview)
            {
                _busyPreview = job.PreviewText;
                UpdateLivePreview();
            }
            _btnCancel.Enabled = !job.CancelRequested;
            if (_busyPercent >= 0) { if (_marquee.Enabled) _marquee.Stop(); }
            else if (Visible && !_marquee.Enabled) _marquee.Start();
            Invalidate();
        }

        private void UpdateLivePreview()
        {
            if (CurrentState != State.Busy) return;
            if (!string.IsNullOrEmpty(_busyPreview))
            {
                string text = _busyPreview;
                _lblLiveTitle.Text = _busyWords > 0
                    ? "Распознанный текст · " + _busyWords + " " + WordCountWord(_busyWords)
                    : "Распознанный текст";
                _preview.SetText(text, true, false);
            }
            else
            {
                _lblLiveTitle.Text = "Распознанный текст";
                _preview.SetText("Текст появится здесь по мере распознавания…", false, true);
            }
        }

        protected override void OnEscape()
        {
            // Esc (and ×) just closes the window: the job keeps running in the background.
            base.OnEscape();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_marquee.Enabled) _marquee.Stop();
            base.OnFormClosing(e);
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (!Visible && _marquee != null && _marquee.Enabled) _marquee.Stop();
        }

        // ================= Result actions =================
        private string DefaultSaveDir()
        {
            try
            {
                string dir = Path.GetDirectoryName(_sourcePath);
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) return dir;
                if (Settings.Current != null && !string.IsNullOrEmpty(Settings.Current.SaveDir) && Directory.Exists(Settings.Current.SaveDir)) return Settings.Current.SaveDir;
            }
            catch { }
            try { return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory); } catch { return ""; }
        }

        private void SaveToFolder()
        {
            if (_result == null || CurrentState != State.Done) return;
            using (var dlg = new FolderBrowserDialog
            {
                Description = "Куда сохранить расшифровку (SRT и TXT)",
                SelectedPath = DefaultSaveDir(),
                ShowNewFolderButton = true
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                string srt, txt, err;
                if (TinyAsr.SaveToFolder(_result, dlg.SelectedPath, out srt, out txt, out err))
                {
                    string what = srt != null ? Path.GetFileName(srt) + " и " + Path.GetFileName(txt) : Path.GetFileName(txt);
                    Main.Toast("Сохранено: " + what + " → " + dlg.SelectedPath, 3200);
                }
                else
                {
                    Main.Toast("Не удалось сохранить: " + (err ?? "неизвестная ошибка"), 3600);
                }
            }
        }

        private void SaveTxtAs()
        {
            if (_result == null || CurrentState != State.Done) return;
            string baseName = string.IsNullOrEmpty(_result.SourceBase) ? "transcript" : _result.SourceBase;
            using (var dlg = new SaveFileDialog
            {
                Title = "Сохранить расшифровку как TXT",
                Filter = "Текстовый файл (*.txt)|*.txt|Все файлы|*.*",
                DefaultExt = "txt",
                AddExtension = true,
                OverwritePrompt = true,
                FileName = baseName + ".txt",
                InitialDirectory = DefaultSaveDir()
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                string err;
                if (TinyAsr.SaveTxtAs(_result, dlg.FileName, out err))
                    Main.Toast("Сохранено: " + Path.GetFileName(dlg.FileName), 2400);
                else
                    Main.Toast("Не удалось сохранить: " + (err ?? "неизвестная ошибка"), 3600);
            }
        }

        private void OpenCacheFolder()
        {
            try
            {
                if (_result != null && !string.IsNullOrEmpty(_result.SrtPath) && File.Exists(_result.SrtPath))
                    Process.Start("explorer.exe", "/select,\"" + _result.SrtPath + "\"");
                else
                {
                    Directory.CreateDirectory(TinyAsr.CacheDir);
                    Process.Start("explorer.exe", "\"" + TinyAsr.CacheDir + "\"");
                }
            }
            catch { Main.Toast("Не удалось открыть папку кеша", 2400); }
        }

        // ================= Painting =================
        protected override void OnPaintBody(Graphics g, Theme t)
        {
            if (CurrentState != State.Busy) return;
            var bar = new RectangleF(Ui.P(24), _busyBarY, Width - Ui.P(48), Ui.P(6));
            Ui.FillRound(g, t.SurfaceHi2, bar, Ui.Pf(3));
            float w = bar.Width;
            if (_busyPercent >= 0)
            {
                float fw = Math.Max(Ui.Pf(8), w * Math.Max(0, Math.Min(100, _busyPercent)) / 100f);
                Ui.FillRound(g, t.Accent, new RectangleF(bar.X, bar.Y, fw, bar.Height), Ui.Pf(3));
            }
            else
            {
                float seg = Math.Max(Ui.Pf(40), w * 0.28f);
                float travel = w + seg;
                float x = bar.X - seg + travel * _marqueePos;
                var saved = g.Save();
                using (var clip = Ui.Round(bar, Ui.Pf(3))) g.SetClip(clip, System.Drawing.Drawing2D.CombineMode.Intersect);
                Ui.FillRound(g, t.Accent, new RectangleF(x, bar.Y, seg, bar.Height), Ui.Pf(3));
                g.Restore(saved);
            }
            if (_busyPercent >= 0)
            {
                Ui.DrawText(g, _busyPercent + "%", Ui.Font(12.5f), t.Text3,
                    new RectangleF(Ui.P(24), _busyTextY, Width - Ui.P(48), Ui.P(24)), Ui.SfRight);
            }
        }

        private void SetClientHeight(int h)
        {
            if (ClientSize.Height == h) return;
            ClientSize = new Size(ClientSize.Width, h);
            if (Visible) Recenter();
        }

        protected override void Relayout()
        {
            int W = Width;
            if (W <= 0) return;
            int pad = Ui.P(24);
            int cw = W - 2 * pad;
            int y = Ui.P(56);
            _lblFile.SetBounds(pad, y, cw, Ui.P(24));
            y += Ui.P(24);
            _lblPath.SetBounds(pad, y, cw, Ui.P(18));
            y += Ui.P(18) + Ui.P(14);

            // visibility per state
            bool input = CurrentState == State.Input, busy = CurrentState == State.Busy, done = CurrentState == State.Done, error = CurrentState == State.Error;
            _lblSub.Visible = _lblLangTitle.Visible = _ddLang.Visible = _lblLangHint.Visible = _btnStart.Visible = input;
            _lblStage.Visible = _lblDetail.Visible = _lblLiveTitle.Visible = _lblBusyNote.Visible = busy;
            _preview.Visible = busy || done;
            _lblDoneTitle.Visible = _lblDoneInfo.Visible = _lblCache.Visible = _btnSaveFolder.Visible = _btnSaveTxt.Visible = _btnOpenCache.Visible = _btnDone.Visible = _lnkRedo.Visible = done;
            _lblError.Visible = _lblErrorHint.Visible = _btnRetry.Visible = error;
            _btnCancel.Visible = !done;
            bool stopRequested = busy && _job != null && _job.CancelRequested;
            if (!busy) _btnCancel.Enabled = true;
            else if (stopRequested) _btnCancel.Enabled = false;

            if (input)
            {
                int subH = WrapH(_lblSub.Text, _lblSub.Font, cw);
                _lblSub.SetBounds(pad, y, cw, subH);
                y += subH + Ui.P(16);
                int rowH = Ui.P(42);
                int ddW = Ui.P(220);
                _lblLangTitle.SetBounds(pad, y, cw - ddW - Ui.P(12), rowH);
                _ddLang.SetBounds(W - pad - ddW, y + (rowH - Ui.P(40)) / 2, ddW, Ui.P(40));
                y += rowH + Ui.P(6);
                int hintH = WrapH(_lblLangHint.Text, _lblLangHint.Font, cw);
                _lblLangHint.SetBounds(pad, y, cw, hintH);
                y += hintH + Ui.P(22);
                _btnStart.SetBounds(W - pad - Ui.P(168) - Ui.P(8) - Ui.P(116), y, Ui.P(168), Ui.P(40));
                _btnCancel.SetText("Закрыть");
                _btnCancel.SetBounds(W - pad - Ui.P(116), y, Ui.P(116), Ui.P(40));
                y += Ui.P(40) + pad;
                SetClientHeight(y);
                Invalidate();
                return;
            }

            if (busy)
            {
                y += Ui.P(4);
                _busyBarY = y;
                y += Ui.P(6) + Ui.P(14);
                _busyTextY = y;
                _lblStage.SetBounds(pad, y, cw - Ui.P(64), Ui.P(24));
                y += Ui.P(24) + Ui.P(2);
                _lblDetail.SetBounds(pad, y, cw, Ui.P(20));
                y += Ui.P(20) + Ui.P(12);
                _lblLiveTitle.SetBounds(pad, y, cw, Ui.P(20));
                y += Ui.P(20) + Ui.P(6);
                _preview.SetBounds(pad, y, cw, Ui.P(150));
                y += Ui.P(150) + Ui.P(10);
                int noteH = WrapH(_lblBusyNote.Text, _lblBusyNote.Font, cw);
                _lblBusyNote.SetBounds(pad, y, cw, noteH);
                y += noteH + Ui.P(14);
                _btnCancel.SetText(stopRequested ? "Останавливаем…" : "Остановить");
                _btnCancel.SetBounds(W - pad - Ui.P(156), y, Ui.P(156), Ui.P(40));
                y += Ui.P(40) + pad;
                SetClientHeight(y);
                Invalidate();
                return;
            }

            if (done)
            {
                _lblDoneTitle.SetBounds(pad, y, cw, Ui.P(26));
                y += Ui.P(26) + Ui.P(2);
                int infoH = WrapH(_lblDoneInfo.Text, _lblDoneInfo.Font, cw);
                _lblDoneInfo.SetBounds(pad, y, cw, Math.Max(Ui.P(20), infoH));
                y += Math.Max(Ui.P(20), infoH) + Ui.P(12);
                _preview.SetBounds(pad, y, cw, Ui.P(128));
                y += Ui.P(128) + Ui.P(10);
                _lblCache.SetBounds(pad, y, cw, Ui.P(18));
                y += Ui.P(18) + Ui.P(14);

                int gap = Ui.P(8);
                int bw1 = Ui.P(196), bw2 = Ui.P(188), bw3 = Ui.P(140);
                int total = bw1 + bw2 + bw3 + 2 * gap;
                int startX = pad + Math.Max(0, (cw - total) / 2);
                _btnSaveFolder.SetBounds(startX, y, bw1, Ui.P(40));
                _btnSaveTxt.SetBounds(startX + bw1 + gap, y, bw2, Ui.P(40));
                _btnOpenCache.SetBounds(startX + bw1 + gap + bw2 + gap, y, bw3, Ui.P(40));
                y += Ui.P(40) + Ui.P(10);
                _lnkRedo.SetBounds(pad, y + Ui.P(7), Ui.P(190), Ui.P(26));
                _btnDone.SetBounds(W - pad - Ui.P(116), y, Ui.P(116), Ui.P(40));
                y += Ui.P(40) + pad;
                SetClientHeight(y);
                Invalidate();
                return;
            }

            // error
            int errH = WrapH(_lblError.Text, _lblError.Font, cw);
            _lblError.SetBounds(pad, y, cw, errH);
            y += errH + Ui.P(4);
            int hintH2 = WrapH(_lblErrorHint.Text, _lblErrorHint.Font, cw);
            _lblErrorHint.SetBounds(pad, y, cw, hintH2);
            y += hintH2 + Ui.P(22);
            _btnRetry.SetBounds(W - pad - Ui.P(160) - Ui.P(8) - Ui.P(116), y, Ui.P(160), Ui.P(40));
            _btnCancel.SetText("Закрыть");
            _btnCancel.SetBounds(W - pad - Ui.P(116), y, Ui.P(116), Ui.P(40));
            y += Ui.P(40) + pad;
            SetClientHeight(y);
            Invalidate();
        }
    }

    /// <summary>Outlined select-style button with a chevron; opens the language picker on click.</summary>
    internal sealed class DropdownButton : Control
    {
        public new string Text = "";
        private bool _hover, _down;

        public DropdownButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            TabStop = true;
            Cursor = Cursors.Hand;
        }

        public void SetText(string s) { if (Text == s) return; Text = s ?? ""; Invalidate(); }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { _down = true; Focus(); Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (_down && e.Button == MouseButtons.Left && ClientRectangle.Contains(e.Location)) { _down = false; Invalidate(); OnClick(EventArgs.Empty); }
            else { _down = false; Invalidate(); }
            base.OnMouseUp(e);
        }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override bool IsInputKey(Keys k) { if (k == Keys.Space || k == Keys.Enter) return true; return base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { OnClick(EventArgs.Empty); e.Handled = true; } base.OnKeyDown(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Ui.HighQuality(g);
            var t = Theme.Current;
            var r = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
            float rad = Ui.Pf(8);
            bool focus = Focused;
            if (t.Strofy)
            {
                Ui.FillRound(g, t.Bg, r, rad);
                Ui.StrokeRound(g, focus ? t.Text : (_hover ? t.Text2 : t.Border), r, rad, focus ? Math.Max(1.2f, Ui.Pf(1.2f)) : 1f);
            }
            else
            {
                Ui.FillRound(g, t.SurfaceHi, r, rad);
                Ui.StrokeRound(g, focus || _hover ? t.Accent : t.Border, r, rad, focus ? 1.8f : 1f);
            }
            int padX = Ui.P(14);
            int chev = Ui.P(22);
            var f = Ui.Font(13f);
            Ui.DrawText(g, Text, f, t.Text, new RectangleF(padX, 0, Math.Max(10, Width - padX - chev - Ui.P(6)), Height), Ui.SfLeft);
            Ico.Draw(g, Ico.ExpandMore, t.Text3, Width - chev / 2f - Ui.P(8), Height / 2f, Ui.Pf(20));
        }
    }

    /// <summary>Rounded frame that hosts a read-only, scrollable multiline text preview.
    /// The native scrollbar is hidden (it stayed bright white in the dark theme): scrolling works
    /// with the mouse wheel over the box, PgUp/PgDn and arrow keys after a click.</summary>
    internal sealed class PreviewBox : Control
    {
        public readonly TextBox Box;
        private const int EM_LINESCROLL = 0x00B6;
        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Auto)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        public PreviewBox()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Box = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                BorderStyle = BorderStyle.None,
                ScrollBars = ScrollBars.None,
                WordWrap = true,
                Font = Ui.Font(12.5f),
                TabStop = false
            };
            Controls.Add(Box);
        }

        public void ApplyTheme()
        {
            var t = Theme.Current;
            Box.BackColor = t.Strofy ? t.Bg : t.SurfaceHi;
            Box.ForeColor = t.Text;
            Invalidate();
        }

        /// <summary>Shows text in the preview; placeholder renders it in the muted colour.</summary>
        public void SetText(string text, bool scrollEnd, bool placeholder)
        {
            var t = Theme.Current;
            Box.ForeColor = placeholder ? t.Text3 : t.Text;
            string norm = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r\n");
            if (Box.Text != norm) Box.Text = norm;
            try
            {
                if (scrollEnd) { Box.SelectionStart = Box.TextLength; Box.ScrollToCaret(); }
                else Box.Select(0, 0);
            }
            catch { }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (Box.IsHandleCreated)
            {
                try
                {
                    int lines = -Math.Sign(e.Delta) * 3;
                    SendMessage(Box.Handle, EM_LINESCROLL, IntPtr.Zero, (IntPtr)lines);
                    return;
                }
                catch { }
            }
            base.OnMouseWheel(e);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            int px = Ui.P(12), py = Ui.P(10);
            Box.SetBounds(px, py, Math.Max(10, Width - 2 * px), Math.Max(10, Height - 2 * py));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Ui.HighQuality(g);
            var t = Theme.Current;
            var box = Box.BackColor;
            Ui.FillRound(g, box, new RectangleF(0, 0, Width, Height), Ui.Pf(8));
            Ui.StrokeRound(g, t.Border, new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), Ui.Pf(8), 1f);
        }
    }

    /// <summary>Scrollable popup list for choosing the transcription language (55+ entries, no submenu needed).</summary>
    internal sealed class LanguagePickerPopup : Form
    {
        internal sealed class Item
        {
            public string Code = "", Name = "";
            public bool Separator, Checked;
        }

        private readonly List<Item> _items;
        private readonly Action<string> _onPick;
        private readonly int _itemH, _sepH, _padV, _contentH;
        private int _scroll, _sel = -1, _hot = -1;

        private LanguagePickerPopup(List<Item> items, Rectangle anchorScreen, Action<string> onPick)
        {
            _items = items;
            _onPick = onPick;
            var t = Theme.Current;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = t.Surface;
            TopMost = true;
            KeyPreview = true;
            _itemH = Ui.P(34);
            _sepH = Ui.P(9);
            _padV = Ui.P(6);

            int maxName = 0;
            using (var g = CreateGraphics())
            {
                var f = Ui.Font(13f);
                foreach (var it in items)
                {
                    if (it.Separator) continue;
                    int w = (int)Math.Ceiling(g.MeasureString(it.Name, f, 1000, Ui.SfLeft).Width);
                    if (w > maxName) maxName = w;
                }
            }
            int checkW = Ui.P(26);
            int width = Math.Max(anchorScreen.Width, checkW + Ui.P(24) + maxName + Ui.P(34));
            width = Math.Min(width, Ui.P(420));
            _contentH = _padV * 2;
            foreach (var it in items) _contentH += it.Separator ? _sepH : _itemH;

            var scr = Screen.FromRectangle(anchorScreen).WorkingArea;
            int maxH = (int)(scr.Height * 0.72);
            int height = Math.Min(_contentH, maxH);
            int x = anchorScreen.Left;
            if (x + width > scr.Right) x = scr.Right - width;
            if (x < scr.Left) x = scr.Left;
            int y = anchorScreen.Bottom + Ui.P(4);
            if (y + height > scr.Bottom) y = anchorScreen.Top - Ui.P(4) - height;
            if (y < scr.Top) y = scr.Top;
            Bounds = new Rectangle(x, y, width, height);

            for (int i = 0; i < items.Count; i++)
            {
                if (items[i].Separator) continue;
                if (items[i].Checked) { _sel = i; break; }
            }
            if (_sel < 0) _sel = FirstSelectable();
            EnsureVisible(_sel);

            BuildRegion();
            Deactivate += (s, e) => { if (!IsDisposed) Close(); };
        }

        private void BuildRegion()
        {
            using (var p = Ui.Round(new RectangleF(0, 0, Width, Height), Ui.Pf(13)))
                Region = new Region(p);
        }

        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= 0x80; cp.ClassStyle |= 0x20000; return cp; }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            try
            {
                int ver = Environment.OSVersion.Version.Build;
                if (ver >= 22000) { int pref = 2; Native.NativeMethods.DwmSetWindowAttribute(Handle, 33, ref pref, 4); }
            }
            catch { }
        }

        public static void Show(Control anchor, List<Item> items, string current, Action<string> onPick)
        {
            if (items == null || items.Count == 0) return;
            foreach (var it in items)
                it.Checked = !it.Separator && string.Equals(it.Code, current ?? "auto", StringComparison.OrdinalIgnoreCase);
            TipWindow.HideTip();
            var form = anchor.FindForm();
            var rect = anchor.RectangleToScreen(anchor.ClientRectangle);
            var popup = new LanguagePickerPopup(items, rect, onPick);
            if (form != null && form.Visible) popup.Show(form); else popup.Show();
            popup.Activate();
        }

        private int FirstSelectable()
        {
            for (int i = 0; i < _items.Count; i++) if (!_items[i].Separator) return i;
            return -1;
        }

        private int NextSelectable(int from, int dir)
        {
            int n = _items.Count;
            for (int step = 1; step <= n; step++)
            {
                int i = ((from + dir * step) % n + n) % n;
                if (!_items[i].Separator) return i;
            }
            return from;
        }

        private int RowTop(int index)
        {
            int y = _padV;
            for (int i = 0; i < index; i++) y += _items[i].Separator ? _sepH : _itemH;
            return y;
        }

        private int ContentHeightOf(int index)
        {
            int h = _padV;
            for (int i = 0; i < index; i++) h += _items[i].Separator ? _sepH : _itemH;
            return h;
        }

        private void EnsureVisible(int index)
        {
            if (index < 0) return;
            int top = ContentHeightOf(index) - _padV;
            int bottom = top + _itemH + _padV;
            int maxScroll = Math.Max(0, _contentH - Height);
            if (top < _scroll) _scroll = Math.Max(0, top);
            else if (bottom > _scroll + Height) _scroll = Math.Min(maxScroll, bottom - Height);
            _scroll = Math.Max(0, Math.Min(maxScroll, _scroll));
        }

        private int HitTest(Point p)
        {
            if (p.X < 0 || p.X >= Width) return -1;
            int y = _padV - _scroll;
            for (int i = 0; i < _items.Count; i++)
            {
                int h = _items[i].Separator ? _sepH : _itemH;
                if (p.Y >= y && p.Y < y + h) return _items[i].Separator ? -1 : i;
                y += h;
            }
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int h = HitTest(e.Location);
            if (h != _hot) { _hot = h; Cursor = h >= 0 ? Cursors.Hand : Cursors.Default; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e) { _hot = -1; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                int h = HitTest(e.Location);
                if (h >= 0) Activate(h);
            }
            else if (e.Button == MouseButtons.Right) Close();
            base.OnMouseDown(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            int maxScroll = Math.Max(0, _contentH - Height);
            if (maxScroll > 0)
            {
                int ns = Math.Max(0, Math.Min(maxScroll, _scroll - e.Delta / 120 * Ui.P(96)));
                if (ns != _scroll) { _scroll = ns; Invalidate(); }
            }
            base.OnMouseWheel(e);
        }

        private void Activate(int index)
        {
            if (index < 0 || index >= _items.Count) return;
            var it = _items[index];
            if (it.Separator) return;
            var action = _onPick;
            string code = it.Code;
            Close();
            action?.Invoke(code);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape) { Close(); return true; }
            if (keyData == Keys.Down || keyData == Keys.Up)
            {
                _sel = NextSelectable(_sel < 0 ? FirstSelectable() : _sel, keyData == Keys.Down ? 1 : -1);
                _hot = -1;
                EnsureVisible(_sel);
                Invalidate();
                return true;
            }
            if (keyData == Keys.Home) { _sel = FirstSelectable(); EnsureVisible(_sel); Invalidate(); return true; }
            if (keyData == Keys.End) { for (int i = _items.Count - 1; i >= 0; i--) if (!_items[i].Separator) { _sel = i; break; } EnsureVisible(_sel); Invalidate(); return true; }
            if (keyData == Keys.Enter || keyData == Keys.Space)
            {
                if (_sel >= 0) Activate(_sel);
                return true;
            }
            if (keyData == Keys.PageDown) { _scroll = Math.Min(Math.Max(0, _contentH - Height), _scroll + Height - _itemH); Invalidate(); return true; }
            if (keyData == Keys.PageUp) { _scroll = Math.Max(0, _scroll - Height + _itemH); Invalidate(); return true; }
            if (keyData == Keys.Tab) { Close(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Ui.HighQuality(g);
            var t = Theme.Current;
            float rad = Ui.Pf(t.Strofy ? 10 : 13);
            Color bg = t.Strofy ? t.Surface : (t.Dark ? Color.FromArgb(0xF6, 0x20, 0x23, 0x29) : Color.FromArgb(0xFC, 0xFF, 0xFF, 0xFF));
            Color border = t.Strofy ? t.Border : (t.Dark ? Color.FromArgb(0x40, 0x44, 0x4D) : Color.FromArgb(0xDD, 0xE0, 0xE4));
            Ui.FillRound(g, bg, new RectangleF(0, 0, Width, Height), rad);
            Ui.StrokeRound(g, border, new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), rad, 1f);

            int checkW = Ui.P(26);
            int padX = Ui.P(8);
            var f = Ui.Font(13f);
            var fBold = Ui.Font(13f, FontStyle.Bold);
            int y = _padV - _scroll;
            for (int i = 0; i < _items.Count; i++)
            {
                var it = _items[i];
                int h = it.Separator ? _sepH : _itemH;
                if (y + h >= 0 && y <= Height)
                {
                    if (it.Separator)
                    {
                        Color sep = t.Strofy ? t.Border : (t.Dark ? Color.FromArgb(0x33, 0x37, 0x40) : Color.FromArgb(0xE2, 0xE5, 0xE9));
                        g.DrawLine(Ui.Pen(sep, 1f), Ui.Pf(12), y + _sepH / 2f, Width - Ui.Pf(12), y + _sepH / 2f);
                    }
                    else
                    {
                        bool hl = i == _sel || i == _hot;
                        if (hl)
                        {
                            Color hlCol = t.Strofy ? t.SurfaceHi : (t.Dark ? Color.FromArgb(0x34, 0x38, 0x41) : Color.FromArgb(0xEE, 0xEF, 0xF2));
                            Ui.FillRound(g, hlCol, new RectangleF(padX, y + Ui.P(1), Width - 2 * padX, _itemH - Ui.P(2)), Ui.Pf(t.Strofy ? 6 : 9));
                        }
                        float x = padX + Ui.P(2);
                        if (it.Checked) Ico.Draw(g, Ico.Check, t.Accent, x + checkW / 2f - Ui.P(2), y + _itemH / 2f, Ui.Pf(17));
                        x += checkW;
                        Ui.DrawText(g, it.Name, it.Checked ? fBold : f, t.Text, new RectangleF(x, y, Math.Max(10, Width - x - Ui.P(12)), _itemH), Ui.SfLeft);
                    }
                }
                y += h;
            }

            // Scrollbar
            if (_contentH > Height)
            {
                int trackX = Width - Ui.P(7);
                int trackTop = Ui.P(8), trackH = Height - Ui.P(16);
                Ui.FillRound(g, t.SurfaceHi2, new RectangleF(trackX, trackTop, Ui.P(4), trackH), Ui.Pf(2));
                float ratio = (float)Height / _contentH;
                float th = Math.Max(Ui.P(24), trackH * ratio);
                float ty = trackTop + (trackH - th) * (_scroll / (float)Math.Max(1, _contentH - Height));
                Ui.FillRound(g, t.Text3, new RectangleF(trackX, ty, Ui.P(4), th), Ui.Pf(2));
            }
        }
    }
}
