using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Ultra.Core;

namespace Ultra.Controls
{
    internal sealed partial class MainForm
    {
        private ReleaseInfo _updateInfo;
        private bool _updateChecking;
        private bool _updateDownloading;
        private bool _updateInstalling;
        private bool _updateChecked;
        private int _updatePercent = -1;
        private string _updateError = "";
        private CancellationTokenSource _updateCts;

        public ReleaseInfo UpdateInfo => _updateInfo;
        public bool UpdateChecking => _updateChecking;
        public bool UpdateDownloading => _updateDownloading;
        public bool UpdateBusy => _updateChecking || _updateDownloading || _updateInstalling;
        public bool UpdateChecked => _updateChecked;
        public int UpdatePercent => _updatePercent;
        public string UpdateError => _updateError;

        public string UpdateStatusText
        {
            get
            {
                if (_updateChecking) return "Проверка обновлений на GitHub…";
                if (_updateDownloading)
                    return _updatePercent >= 0 ? "Загрузка обновления… " + _updatePercent + "%" : "Загрузка обновления…";
                if (_updateInstalling) return "Запуск установщика…";
                if (!string.IsNullOrEmpty(_updateError)) return "Не удалось проверить обновления: " + _updateError;
                if (_updateInfo != null && _updateInfo.HasAsset)
                    return "Доступно обновление " + _updateInfo.Version + " (установлена " + Settings.AppVersion + ")";
                if (_updateInfo != null)
                    return "Доступна версия " + _updateInfo.Version + ", но в релизе нет установщика — скачайте вручную со страницы релиза.";
                if (_updateChecked) return "Установлена последняя версия (" + Settings.AppVersion + ").";
                return "Нажмите «Проверить обновления», чтобы узнать о новой версии.";
            }
        }

        public void RefreshUpdateUi()
        {
            try { if (_settingsPanel != null && _settingsPanel.Visible) _settingsPanel.RefreshUpdateUi(); } catch { }
        }

        /// <summary>Starts a check against GitHub Releases (latest published release vs. running version).</summary>
        public void StartUpdateCheck(bool userInitiated)
        {
            if (_updateChecking || _updateDownloading || _updateInstalling) return;
            _updateChecking = true;
            _updateError = "";
            RefreshUpdateUi();
            string cur = Settings.AppVersion;
            Task.Run(() =>
            {
                string err;
                var info = Updates.FetchLatest(cur, out err);
                PostToUi(() =>
                {
                    _updateChecking = false;
                    _updateChecked = true;
                    S.UpdateLastCheck = DateTime.UtcNow.ToString("O");
                    S.Save();
                    if (info == null)
                    {
                        _updateError = err ?? "нет связи с GitHub";
                        if (userInitiated) Toast("Не удалось проверить обновления");
                    }
                    else
                    {
                        _updateError = "";
                        bool newer = Updates.IsNewer(info.Tag, cur);
                        _updateInfo = newer ? info : null;
                        if (newer && !userInitiated) Toast("Доступно обновление Ultra " + info.Version + " — Настройки → Обновления Ultra");
                        else if (userInitiated)
                        {
                            if (newer) Toast("Доступно обновление Ultra " + info.Version);
                            else Toast("Установлена последняя версия (" + cur + ")");
                        }
                    }
                    RefreshUpdateUi();
                });
            });
        }

        /// <summary>Downloads the installer asset of the found release and hands over to it.</summary>
        public void StartUpdateInstall()
        {
            if (_updateDownloading || _updateInstalling) return;
            if (_updateChecking) return;
            if (_updateInfo == null || !_updateInfo.HasAsset)
            {
                Toast("Обновление не найдено — нажмите «Проверить обновления»");
                return;
            }
            _updateDownloading = true;
            _updatePercent = 0;
            _updateError = "";
            RefreshUpdateUi();
            var info = _updateInfo;
            string dir = Path.Combine(Path.GetTempPath(), "UltraUpdate");
            try { Directory.CreateDirectory(dir); } catch { }
            string name = string.IsNullOrEmpty(info.AssetName) ? "Ultra-Setup.exe" : info.AssetName;
            string dest = Path.Combine(dir, name);
            var cts = new CancellationTokenSource();
            _updateCts = cts;
            Task.Run(() =>
            {
                string err;
                bool ok = Updates.DownloadAsset(info, dest, pct =>
                {
                    if (pct != _updatePercent)
                    {
                        _updatePercent = pct;
                        PostToUi(RefreshUpdateUi);
                    }
                }, cts.Token, out err);
                PostToUi(() =>
                {
                    _updateDownloading = false;
                    if (_updateCts == cts) _updateCts = null;
                    if (!ok)
                    {
                        _updateError = err ?? "ошибка загрузки";
                        if (!cts.IsCancellationRequested) Toast("Не удалось скачать обновление");
                        RefreshUpdateUi();
                        return;
                    }
                    _updatePercent = 100;
                    LaunchUpdateInstaller(dest);
                });
            });
        }

        private void LaunchUpdateInstaller(string path)
        {
            try
            {
                _updateInstalling = true;
                RefreshUpdateUi();
                Perf.Mark("update installer launch: " + path);
                // Silent in-place upgrade: the installer closes Ultra (CloseApplications), swaps files and
                // starts the new version again (see [Run] WizardSilent in installer/ultra.iss).
                var psi = new ProcessStartInfo
                {
                    FileName = path,
                    Arguments = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART",
                    UseShellExecute = true,
                };
                Process.Start(psi);
                ExitApplication();
            }
            catch (Exception ex)
            {
                _updateInstalling = false;
                _updateError = ex.Message;
                RefreshUpdateUi();
                Toast("Не удалось запустить установщик");
            }
        }

        public void CancelUpdateDownload()
        {
            try { _updateCts?.Cancel(); } catch { }
        }

        /// <summary>Once-a-day background check on launch (when enabled in settings).</summary>
        public void AutoCheckUpdatesIfDue()
        {
            try
            {
                if (!S.AutoCheckUpdates || _updateChecked || _updateChecking || _updateDownloading) return;
                DateTime last;
                if (!DateTime.TryParse(S.UpdateLastCheck, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out last)) last = DateTime.MinValue;
                if (last != DateTime.MinValue)
                {
                    var l = last.Kind == DateTimeKind.Utc ? last : (last.Kind == DateTimeKind.Local ? last.ToUniversalTime() : DateTime.SpecifyKind(last, DateTimeKind.Utc));
                    if (DateTime.UtcNow - l < TimeSpan.FromHours(12)) return;
                }
                StartUpdateCheck(false);
            }
            catch { }
        }
    }
}
