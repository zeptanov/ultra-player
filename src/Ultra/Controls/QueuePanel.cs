using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;
using Ultra.Core;
using Ultra.UI;

namespace Ultra.Controls
{
    /// <summary>Right-side queue panel: custom-drawn virtualized list with hover, remove and drag-reorder.</summary>
    internal sealed class QueuePanel : Control
    {
        private readonly MainForm _main;
        private int _hover = -1;
        private int _hoverRemove = -1;
        private int _scroll;
        private int _dropIndex = -1;
        private bool _dragOverFiles;
        private RectangleF _listRect;
        private RectangleF _closeRect, _clearRect;
        private bool _hotClose, _hotClear;
        private int _pressedRow = -1;
        private int _dragFrom = -1;
        private Point _dragStart;
        private bool _dragging;
        private int _clearArmedTick;
        private double _wheelAcc;

        public QueuePanel(MainForm main)
        {
            _main = main;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Current.Surface;
            TabStop = false;
            AllowDrop = true;
            MouseWheel += (s, e) =>
            {
                HandleWheelDelta(e.Delta);
                var h = e as HandledMouseEventArgs;
                if (h != null) h.Handled = true;
            };
            DragEnter += (s, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) { e.Effect = DragDropEffects.Copy; _dragOverFiles = true; _dropIndex = _main.Queue.Count; Invalidate(); } };
            DragOver += (s, e) =>
            {
                if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
                e.Effect = DragDropEffects.Copy;
                var p = PointToClient(new Point(e.X, e.Y));
                int ni = Math.Max(0, Math.Min(_main.Queue.Count, (p.Y - HeaderH - Ui.P(8) + _scroll + RowH / 2) / RowH));
                if (ni != _dropIndex) { _dropIndex = ni; Invalidate(); }
            };
            DragLeave += (s, e) => { _dragOverFiles = false; _dropIndex = -1; Invalidate(); };
            DragDrop += (s, e) =>
            {
                _dragOverFiles = false;
                int idx = _dropIndex; _dropIndex = -1; Invalidate();
                if (e.Data.GetDataPresent(DataFormats.FileDrop))
                    _main.ActDropFiles((string[])e.Data.GetData(DataFormats.FileDrop), idx < 0 ? _main.Queue.Count : idx, true);
            };
        }

        public void ApplyStyle() { BackColor = Theme.Current.Surface; Invalidate(); }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x84 && _main != null && _main.ChromeHitTest(m.HWnd, m.LParam, ref m)) return;
            base.WndProc(ref m);
        }

        private int HeaderH => Ui.P(52);
        private int RowH => Ui.P(58);
        private int _listY => HeaderH + Ui.P(50);

        /// <summary>Applies a raw WM_MOUSEWHEEL delta (120 units = one notch).</summary>
        public void HandleWheelDelta(int delta)
        {
            if (delta == 0) return;
            _wheelAcc += delta / 120.0 * RowH;
            int d = (int)Math.Truncate(_wheelAcc);
            if (d != 0) { _wheelAcc -= d; ScrollBy(-d); }
        }

        private void ScrollBy(int dy)
        {
            int total = (_main.Queue.Count) * RowH + Ui.P(12);
            int visible = Math.Max(1, Height - _listY);
            int max = Math.Max(0, total - visible);
            int ns = Math.Max(0, Math.Min(max, _scroll + dy));
            if (ns != _scroll) { _scroll = ns; Invalidate(); Update(); }
        }

        private int HitRow(Point p)
        {
            if (p.Y < _listY) return -1;
            int i = (p.Y - _listY + _scroll) / RowH;
            return i >= 0 && i < _main.Queue.Count ? i : -1;
        }

        private RectangleF RowRect(int i, int top, int width) => new RectangleF(Ui.P(8), _listY + i * RowH - _scroll, width - Ui.P(16), RowH - Ui.P(4));

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int row = HitRow(e.Location);
            int rem = -1;
            if (row >= 0)
            {
                var rr = RowRect(row, 0, Width);
                var xr = new RectangleF(rr.Right - Ui.P(36), rr.Y + rr.Height / 2f - Ui.P(14), Ui.P(28), Ui.P(28));
                if (xr.Contains(e.Location)) rem = row;
            }
            bool hotClose = _closeRect.Contains(e.Location);
            bool hotClear = _clearRect.Contains(e.Location);
            if (_dragFrom >= 0 && Math.Abs(e.Y - _dragStart.Y) > Ui.P(6))
            {
                // internal reorder
                _dragging = true;
                int di = Math.Max(0, Math.Min(_main.Queue.Count, (e.Y - _listY + _scroll + RowH / 2) / RowH));
                if (di != _dropIndex) { _dropIndex = di; Invalidate(); }
            }
            if (row != _hover || rem != _hoverRemove || hotClose != _hotClose || hotClear != _hotClear)
            {
                int oldHover = _hover, oldRem = _hoverRemove;
                bool oldHotClose = _hotClose, oldHotClear = _hotClear;
                _hover = row; _hoverRemove = rem; _hotClose = hotClose; _hotClear = hotClear;
                var cur = (hotClose || hotClear || rem >= 0) ? Cursors.Hand : Cursors.Default;
                if (Cursor != cur) Cursor = cur;
                // Repaint only the affected bands (old + new hovered row, or the header on button hover).
                if (oldHover != row) InvalidateRow(oldHover);
                if (oldHover != row || oldRem != rem) InvalidateRow(row);
                if (hotClose != oldHotClose || hotClear != oldHotClear) Invalidate(new Rectangle(0, 0, Width, _listY));
            }
            base.OnMouseMove(e);
        }
        private void InvalidateRow(int row)
        {
            if (row < 0) return;
            int top = _listY + row * RowH - _scroll;
            Invalidate(new Rectangle(0, Math.Max(0, top - 4), Width, RowH + 8));
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (_hover != -1 || _hoverRemove != -1 || _hotClose || _hotClear)
            {
                int oldHover = _hover;
                _hover = -1; _hoverRemove = -1; _hotClose = false; _hotClear = false;
                InvalidateRow(oldHover);
                Invalidate(new Rectangle(0, 0, Width, _listY));
            }
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                if (_closeRect.Contains(e.Location)) { _main.TogglePlaylist(false); return; }
                if (_clearRect.Contains(e.Location))
                {
                    if (Environment.TickCount - _clearArmedTick < 2500 && _clearArmedTick != 0) { _clearArmedTick = 0; _main.ActClearQueue(); }
                    else _clearArmedTick = Environment.TickCount;
                    Invalidate();
                    return;
                }
                int row = HitRow(e.Location);
                if (row >= 0)
                {
                    _pressedRow = row; _dragFrom = row; _dragStart = e.Location; _dragging = false;
                }
            }
            else if (e.Button == MouseButtons.Right)
            {
                int row = HitRow(e.Location);
                if (row >= 0) _main.ShowQueueItemMenu(row, PointToScreen(e.Location));
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                int row = HitRow(e.Location);
                if (_dropIndex >= 0 && _dragFrom >= 0 && Math.Abs(e.Y - _dragStart.Y) > Ui.P(6))
                {
                    int to = _dropIndex;
                    if (to > _dragFrom) to--;
                    _main.ActMoveQueueItem(_dragFrom, to);
                    _dropIndex = -1; _dragFrom = -1; _dragging = false;
                    Invalidate();
                    return;
                }
                _dropIndex = -1; _dragging = false; _dragFrom = -1;
                if (row >= 0 && row == _pressedRow)
                {
                    if (_hoverRemove == row && _hoverRemove >= 0) { _main.ActRemoveFromQueue(row); _pressedRow = -1; _hover = -1; return; }
                    _main.ActPlayQueueIndex(row);
                }
                _pressedRow = -1;
                Invalidate();
            }
            base.OnMouseUp(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Ui.HighQuality(g);
            var t = Theme.Current;
            using (var b = new SolidBrush(t.Surface)) g.FillRectangle(b, ClientRectangle);
            using (var pen = new Pen(t.Border, 1f)) g.DrawLine(pen, 0.5f, 0, 0.5f, Height);

            // Header
            var fHead = Ui.Font(15f, FontStyle.Bold);
            Ui.DrawText(g, "Очередь", fHead, t.Text, new RectangleF(Ui.P(18), 0, Width - Ui.P(70), HeaderH), Ui.SfLeft);
            int count = _main.Queue.Count;
            string countText = count.ToString();
            {
                var sz = g.MeasureString("Очередь", fHead);
                Ui.DrawText(g, countText, Ui.Font(12.5f), t.Text3, new RectangleF(Ui.P(18) + sz.Width + Ui.P(8), Ui.P(2), Ui.P(60), HeaderH), Ui.SfLeft);
            }
            _closeRect = new RectangleF(Width - Ui.P(44), (HeaderH - Ui.P(32)) / 2f, Ui.P(32), Ui.P(32));
            if (_hotClose) Ui.FillRound(g, Ui.WithAlpha(t.Text, t.Dark ? 24 : 18), _closeRect, Ui.Pf(8));
            Ico.Draw(g, Ico.Close, _hotClose ? t.Text : t.Text2, _closeRect.X + _closeRect.Width / 2, _closeRect.Y + _closeRect.Height / 2, Ui.Pf(20));
            using (var pen = new Pen(t.Border, 1f)) g.DrawLine(pen, 0, HeaderH - 0.5f, Width, HeaderH - 0.5f);

            // Sub-header band (between header line and list): count on the left, clear on the right
            float subY = HeaderH + Ui.P(10);
            float subH = Ui.P(30);
            _clearRect = RectangleF.Empty;
            if (count > 0)
            {
                bool armed = Environment.TickCount - _clearArmedTick < 2500 && _clearArmedTick != 0;
                string label = armed ? "Нажмите ещё раз" : "Очистить";
                var fClear = Ui.Font(12.5f);
                var sz = g.MeasureString(label, fClear);
                _clearRect = new RectangleF(Width - Ui.P(18) - sz.Width - Ui.P(12), subY, sz.Width + Ui.P(12), subH);
                if (_hotClear) Ui.FillRound(g, Ui.WithAlpha(t.Text, t.Dark ? 22 : 16), _clearRect, Ui.Pf(6));
                Ui.DrawText(g, label, fClear, armed ? t.Error : (_hotClear ? t.Text : t.Text2), _clearRect, Ui.SfCenter);
            }
            {
                string sub = count == 1 ? "1 файл" : count >= 2 && count <= 4 ? count + " файла" : count + " файлов";
                if (count > 0) Ui.DrawText(g, sub, Ui.Font(12f), t.Text3, new RectangleF(Ui.P(18), subY, Width - Ui.P(140), subH), Ui.SfLeft);
            }

            _listRect = new RectangleF(0, _listY, Width, Height - _listY);
            if (count == 0)
            {
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Near, Trimming = StringTrimming.EllipsisWord })
                    g.DrawString("Здесь появятся открытые файлы и ссылки. Перетащите файлы в окно, чтобы добавить их в очередь.", Ui.Font(13f), Ui.Brush(t.Text3), new RectangleF(Ui.P(24), _listY + Ui.P(24), Width - Ui.P(48), Ui.P(120)), sf);
                return;
            }

            int curIdx = _main.QueueIndex;
            g.SetClip(new RectangleF(0, _listY - 2, Width, Height - _listY + 2));
            for (int i = 0; i < count; i++)
            {
                var item = _main.Queue[i];
                var rr = RowRect(i, 0, Width);
                if (rr.Bottom < _listY || rr.Top > Height) continue;
                bool active = i == curIdx;
                bool hover = i == _hover;
                if (hover) Ui.FillRound(g, t.SurfaceHi, rr, Ui.Pf(8));
                else if (active) Ui.FillRound(g, Ui.WithAlpha(t.Accent, t.Dark ? 34 : 22), rr, Ui.Pf(8));

                if (active) Ui.FillRound(g, t.Accent, new RectangleF(rr.X + Ui.P(8), rr.Y + Ui.P(10), Ui.P(3), rr.Height - Ui.P(20)), Ui.Pf(1.5f));

                // Leading: index or state glyph
                float lx = rr.X + Ui.P(26), ly = rr.Y + rr.Height / 2f;
                if (active)
                {
                    bool paused = _main.PlayerPaused;
                    Ico.Draw(g, paused ? Ico.Play : Ico.GraphicEq, t.Accent, lx, ly, Ui.Pf(18));
                }
                else
                {
                    Ui.DrawText(g, (i + 1).ToString(), Ui.Font(11.5f), t.Text3, new RectangleF(rr.X + Ui.P(10), rr.Y, Ui.P(26), rr.Height), Ui.SfCenter);
                }

                float tx = rr.X + Ui.P(46);
                float right = rr.Right - Ui.P(10) - (hover ? Ui.P(34) : 0);
                string title = item.Title ?? PathExt.GetFileNameSafe(item.Source);
                // NB: Ui.Font returns a SHARED cached font — never wrap it in «using», disposing it
                // poisons the cache for every later paint (DrawString → ArgumentException → red X).
                var fRowTitle = active ? Ui.Font(13.5f, FontStyle.Bold) : Ui.Font(13.5f);
                Ui.DrawText(g, title, fRowTitle, t.Text, new RectangleF(tx, rr.Y + Ui.P(7), Math.Max(20, right - tx), Ui.P(22)), Ui.SfLeft);

                string sub;
                if (item.IsOnline) sub = string.IsNullOrEmpty(item.Uploader) ? "Онлайн · " + item.SourceLabel : item.Uploader + " · Онлайн";
                else sub = FormatKind(item) + " · " + item.SourceLabel;
                if (item.DurationHint > 0) sub += " · " + Fmt.Time(item.DurationHint);
                Ui.DrawText(g, sub, Ui.Font(11.5f), t.Text3, new RectangleF(tx, rr.Y + Ui.P(28), Math.Max(20, right - tx), Ui.P(18)), Ui.SfLeft);

                if (hover)
                {
                    var xr = new RectangleF(rr.Right - Ui.P(36), rr.Y + rr.Height / 2f - Ui.P(14), Ui.P(28), Ui.P(28));
                    if (_hoverRemove == i) Ui.FillRound(g, Ui.WithAlpha(t.Text, 22), xr, Ui.Pf(6));
                    Ico.Draw(g, Ico.Close, _hoverRemove == i ? t.Error : t.Text2, xr.X + xr.Width / 2f, xr.Y + xr.Height / 2f, Ui.Pf(16));
                }
            }
            g.ResetClip();

            // Drop indicator
            if (_dropIndex >= 0)
            {
                float y = _listY + _dropIndex * RowH - _scroll;
                if (y < _listY - 4) y = _listY;
                if (y > Height - 4) y = Height - 4;
                using (var pen = new Pen(t.Accent, Math.Max(2f, Ui.Pf(2f))))
                    g.DrawLine(pen, Ui.Pf(10), y, Width - Ui.Pf(10), y);
            }

            // Scrollbar
            int totalH = count * RowH + Ui.P(12);
            int visH = Math.Max(1, Height - _listY);
            if (totalH > visH)
            {
                float th = Math.Max(Ui.P(30), visH * (visH / (float)totalH));
                float ty = _listY + (visH - th) * (_scroll / (float)Math.Max(1, totalH - visH));
                Ui.FillRound(g, Ui.WithAlpha(t.Text3, 70), new RectangleF(Width - Ui.P(6), ty, Ui.P(4), th), Ui.Pf(2));
            }
        }

        private static string FormatKind(MediaItem item)
        {
            switch (item.Kind)
            {
                case MediaKind.Audio: return "Аудио";
                case MediaKind.Image: return "Изображение";
                default: return "Видео";
            }
        }
    }

    internal static class PathExt
    {
        public static string GetFileNameSafe(string path)
        {
            try { return System.IO.Path.GetFileName(path); } catch { return path ?? ""; }
        }
        public static string GetDirectoryNameSafe(string path)
        {
            try { return System.IO.Path.GetDirectoryName(path) ?? ""; } catch { return ""; }
        }
    }
}
