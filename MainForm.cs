// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ShareX.WinKeyPatcher
{
    internal sealed class MainForm : Form
    {
        private static readonly Color BgMain = ColorTranslator.FromHtml("#272727");
        private static readonly Color BgPanel = ColorTranslator.FromHtml("#242424");
        private static readonly Color BgControl = ColorTranslator.FromHtml("#2E2E2E");
        private static readonly Color BgHover = ColorTranslator.FromHtml("#3A3A3A");
        private static readonly Color BorderColor = ColorTranslator.FromHtml("#1F1F1F");
        private static readonly Color SeparatorColor = ColorTranslator.FromHtml("#333333");
        private static readonly Color AccentBlue = ColorTranslator.FromHtml("#09AAFF");
        private static readonly Color AccentBlueHover = ColorTranslator.FromHtml("#26B7FF");
        private static readonly Color AccentFg = ColorTranslator.FromHtml("#111111");
        private static readonly Color TextPrimary = ColorTranslator.FromHtml("#E4E6E7");
        private static readonly Color TextMuted = ColorTranslator.FromHtml("#9CA3AF");
        private static readonly Color StatusSuccess = ColorTranslator.FromHtml("#79B58A");
        private static readonly Color StatusError = ColorTranslator.FromHtml("#D07C7C");
        private static readonly Color StatusWarn = ColorTranslator.FromHtml("#E5B567");

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hWnd, string pszSubAppName, string pszSubIdList);

        private readonly TextBox _pathBox;
        private readonly Button _browseBtn;
        private readonly Label _versionValue;
        private readonly Label _statusBadge;
        private readonly Label _processValue;
        private readonly Button _patchBtn;
        private readonly Button _restoreBtn;
        private readonly Button _launchBtn;
        private readonly CheckBox _autoRestartCheck;
        private readonly TextBox _logBox;

        public MainForm()
        {
            Text = "ShareX WinKey Patcher";
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(540, 468);
            BackColor = BgMain;
            ForeColor = TextPrimary;
            Font = CreateUiFont(9.5f, FontStyle.Regular);

            Icon embeddedIcon = LoadEmbeddedIcon();
            if (embeddedIcon != null)
            {
                Icon = embeddedIcon;
            }

            // Header
            var headerPanel = new Panel
            {
                Dock = DockStyle.Top,
                Height = 70,
                BackColor = BgPanel
            };
            headerPanel.Paint += (s, e) =>
            {
                using (var pen = new Pen(SeparatorColor))
                    e.Graphics.DrawLine(pen, 0, headerPanel.Height - 1, headerPanel.Width, headerPanel.Height - 1);
            };

            var emblemBox = new PictureBox
            {
                Location = new Point(20, 14),
                Size = new Size(42, 42),
                BackColor = Color.Transparent,
                Image = CreateCombinedEmblem(embeddedIcon, 42)
            };

            var titleLabel = new Label
            {
                Text = "ShareX WinKey Patcher",
                Location = new Point(74, 14),
                AutoSize = true,
                Font = CreateUiFont(12f, FontStyle.Bold),
                ForeColor = TextPrimary
            };

            var subtitleLabel = new Label
            {
                Text = "Native Windows-key hotkeys (e.g. Win + Shift + S)",
                Location = new Point(75, 39),
                AutoSize = true,
                Font = CreateUiFont(9f, FontStyle.Regular),
                ForeColor = TextMuted
            };

            headerPanel.Controls.Add(emblemBox);
            headerPanel.Controls.Add(titleLabel);
            headerPanel.Controls.Add(subtitleLabel);

            // Install Location Card (x=20, w=500)
            var pathCard = CreateCard(20, 86, 500, 78);
            var pathLabel = new Label
            {
                Text = "ShareX Folder",
                Location = new Point(14, 10),
                AutoSize = true,
                Font = CreateUiFont(9f, FontStyle.Bold),
                ForeColor = TextPrimary
            };

            _pathBox = new TextBox
            {
                Location = new Point(14, 34),
                Size = new Size(382, 26),
                BackColor = BgControl,
                ForeColor = TextPrimary,
                BorderStyle = BorderStyle.FixedSingle,
                Font = CreateUiFont(9.5f, FontStyle.Regular)
            };
            _pathBox.TextChanged += (s, e) => RefreshStatus();

            _browseBtn = CreateSecondaryButton("Browse...", 404, 33, 82, 27);
            _browseBtn.Click += (s, e) => BrowseFolder();

            pathCard.Controls.Add(pathLabel);
            pathCard.Controls.Add(_pathBox);
            pathCard.Controls.Add(_browseBtn);

            // Status Card (x=20, w=500)
            var statusCard = CreateCard(20, 176, 500, 70);
            var verTitle = new Label
            {
                Text = "Version",
                Location = new Point(14, 13),
                AutoSize = true,
                ForeColor = TextMuted
            };
            _versionValue = new Label
            {
                Text = "-",
                Location = new Point(84, 13),
                AutoSize = true,
                Font = CreateUiFont(9.5f, FontStyle.Bold),
                ForeColor = TextPrimary
            };

            var procTitle = new Label
            {
                Text = "Process",
                Location = new Point(14, 38),
                AutoSize = true,
                ForeColor = TextMuted
            };
            _processValue = new Label
            {
                Text = "-",
                Location = new Point(84, 38),
                AutoSize = true,
                Font = CreateUiFont(9.5f, FontStyle.Regular),
                ForeColor = TextPrimary
            };

            var statusTitle = new Label
            {
                Text = "Status",
                Location = new Point(318, 25),
                AutoSize = true,
                ForeColor = TextMuted
            };
            _statusBadge = new Label
            {
                Text = "CHECKING",
                Location = new Point(372, 21),
                Size = new Size(114, 26),
                TextAlign = ContentAlignment.MiddleCenter,
                Font = CreateUiFont(8.5f, FontStyle.Bold),
                BackColor = BgControl,
                ForeColor = TextPrimary
            };

            statusCard.Controls.Add(verTitle);
            statusCard.Controls.Add(_versionValue);
            statusCard.Controls.Add(procTitle);
            statusCard.Controls.Add(_processValue);
            statusCard.Controls.Add(statusTitle);
            statusCard.Controls.Add(_statusBadge);

            // Auto-close & reopen toggle
            _autoRestartCheck = new CheckBox
            {
                Text = "Auto-close and reopen ShareX when patching",
                Location = new Point(20, 258),
                AutoSize = true,
                Checked = true,
                ForeColor = TextPrimary,
                Font = CreateUiFont(9f, FontStyle.Regular)
            };

            // Action Buttons (x=20, total w=500: 196 + 12 + 140 + 12 + 140)
            _patchBtn = CreateAccentButton("Apply Patch", 20, 288, 196, 36);
            _patchBtn.Click += (s, e) => OnPatchClick();

            _restoreBtn = CreateSecondaryButton("Restore Original", 228, 288, 140, 36);
            _restoreBtn.Click += (s, e) => OnRestoreClick();

            _launchBtn = CreateSecondaryButton("Launch ShareX", 380, 288, 140, 36);
            _launchBtn.Click += (s, e) => OnLaunchClick();

            // Log Output (x=20, w=500)
            var logCard = CreateCard(20, 336, 500, 114);
            _logBox = new TextBox
            {
                Location = new Point(10, 10),
                Size = new Size(480, 94),
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                BackColor = BgPanel,
                ForeColor = TextMuted,
                BorderStyle = BorderStyle.None,
                Font = CreateMonoFont(8.5f)
            };
            logCard.Controls.Add(_logBox);

            Controls.Add(headerPanel);
            Controls.Add(pathCard);
            Controls.Add(statusCard);
            Controls.Add(_autoRestartCheck);
            Controls.Add(_patchBtn);
            Controls.Add(_restoreBtn);
            Controls.Add(_launchBtn);
            Controls.Add(logCard);

            _pathBox.Text = PatcherCore.DetectShareXDirectory();
            Shown += (s, e) =>
            {
                _pathBox.SelectionStart = _pathBox.TextLength;
                _pathBox.SelectionLength = 0;
                _patchBtn.Focus();
            };
            AppendLog("Ready. Re-run anytime after a ShareX update.");
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                int dark = 1;
                DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
                SetWindowTheme(_logBox.Handle, "DarkMode_Explorer", null);
            }
            catch { }
        }

        private static Font CreateUiFont(float size, FontStyle style)
        {
            return new Font("Segoe UI", size, style);
        }

        private static Font CreateMonoFont(float size)
        {
            try
            {
                using (var test = new Font("Cascadia Mono", size))
                {
                    if (string.Equals(test.Name, "Cascadia Mono", StringComparison.OrdinalIgnoreCase))
                        return new Font("Cascadia Mono", size);
                }
            }
            catch { }
            return new Font("Consolas", size);
        }

        private Panel CreateCard(int x, int y, int w, int h)
        {
            var p = new Panel
            {
                Location = new Point(x, y),
                Size = new Size(w, h),
                BackColor = BgPanel
            };
            p.Paint += (s, e) =>
            {
                using (var pen = new Pen(BorderColor))
                    e.Graphics.DrawRectangle(pen, 0, 0, p.Width - 1, p.Height - 1);
            };
            return p;
        }

        private Button CreateAccentButton(string text, int x, int y, int w, int h)
        {
            var btn = new Button
            {
                Text = text,
                Location = new Point(x, y),
                Size = new Size(w, h),
                FlatStyle = FlatStyle.Flat,
                BackColor = AccentBlue,
                ForeColor = AccentFg,
                Font = CreateUiFont(9.5f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            btn.FlatAppearance.BorderSize = 0;
            btn.FlatAppearance.MouseOverBackColor = AccentBlueHover;
            return btn;
        }

        private Button CreateSecondaryButton(string text, int x, int y, int w, int h)
        {
            var btn = new Button
            {
                Text = text,
                Location = new Point(x, y),
                Size = new Size(w, h),
                FlatStyle = FlatStyle.Flat,
                BackColor = BgControl,
                ForeColor = TextPrimary,
                Font = CreateUiFont(9f, FontStyle.Regular),
                Cursor = Cursors.Hand
            };
            btn.FlatAppearance.BorderColor = BorderColor;
            btn.FlatAppearance.BorderSize = 1;
            btn.FlatAppearance.MouseOverBackColor = BgHover;
            return btn;
        }

        private void BrowseFolder()
        {
            using (var dlg = new FolderBrowserDialog())
            {
                dlg.Description = "Select your ShareX installation folder";
                dlg.SelectedPath = Directory.Exists(_pathBox.Text) ? _pathBox.Text : @"C:\Program Files\ShareX";
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    _pathBox.Text = dlg.SelectedPath;
                }
            }
        }

        private void RefreshStatus()
        {
            var info = PatcherCore.Inspect(_pathBox.Text.Trim());
            _versionValue.Text = info.Status == PatchStatus.NotFound ? "Not found" : info.Version;
            _processValue.Text = info.IsRunning ? "Running" : "Stopped";
            _processValue.ForeColor = info.IsRunning ? StatusWarn : TextPrimary;

            switch (info.Status)
            {
                case PatchStatus.Patched:
                    _statusBadge.Text = "PATCHED";
                    _statusBadge.ForeColor = StatusSuccess;
                    _patchBtn.Text = "Applied";
                    break;
                case PatchStatus.PartiallyPatched:
                    _statusBadge.Text = "UPDATE NEEDED";
                    _statusBadge.ForeColor = StatusWarn;
                    _patchBtn.Text = info.IsRunning ? "Close ShareX && Upgrade" : "Upgrade Patch";
                    break;
                case PatchStatus.Original:
                    _statusBadge.Text = "ORIGINAL";
                    _statusBadge.ForeColor = TextPrimary;
                    _patchBtn.Text = info.IsRunning ? "Close ShareX && Patch" : "Apply Patch";
                    break;
                default:
                    _statusBadge.Text = "NOT FOUND";
                    _statusBadge.ForeColor = StatusError;
                    _patchBtn.Text = "Apply Patch";
                    break;
            }

            _patchBtn.Enabled = info.Status != PatchStatus.NotFound;
            _restoreBtn.Enabled = info.Status != PatchStatus.NotFound && info.HasBackups;
            _launchBtn.Enabled = File.Exists(Path.Combine(_pathBox.Text.Trim(), "ShareX.exe"));
        }

        private void OnPatchClick()
        {
            string dir = _pathBox.Text.Trim();
            try
            {
                bool wasRunning = PatcherCore.IsShareXRunningInDir(dir);
                bool reopenAfter = _autoRestartCheck.Checked;

                if (wasRunning)
                {
                    if (!_autoRestartCheck.Checked)
                    {
                        var res = MessageBox.Show(
                            this,
                            "ShareX is currently running and must be closed before patching.\n\nClose ShareX, apply the patch, and reopen it?",
                            "ShareX Running",
                            MessageBoxButtons.YesNo,
                            MessageBoxIcon.Question);
                        if (res != DialogResult.Yes) return;
                        reopenAfter = true;
                    }

                    if (!PatcherCore.CloseShareXInDir(dir, AppendLog))
                    {
                        AppendLog("Error: Could not close ShareX. Please exit it from the tray icon and retry.");
                        return;
                    }
                }

                PatcherCore.ApplyPatch(dir, AppendLog);
                AppendLog("Done! Configure Win+Shift+S in ShareX Hotkey Settings.");

                if (wasRunning && reopenAfter)
                {
                    PatcherCore.LaunchShareX(dir, AppendLog);
                }
            }
            catch (Exception ex)
            {
                AppendLog("Error: " + ex.Message);
            }
            finally
            {
                RefreshStatus();
            }
        }

        private void OnRestoreClick()
        {
            string dir = _pathBox.Text.Trim();
            try
            {
                bool wasRunning = PatcherCore.IsShareXRunningInDir(dir);
                if (wasRunning)
                {
                    if (!PatcherCore.CloseShareXInDir(dir, AppendLog))
                    {
                        AppendLog("Error: Could not close ShareX. Please exit it from the tray icon and retry.");
                        return;
                    }
                }

                PatcherCore.RestoreBackups(dir, AppendLog);
                if (wasRunning && _autoRestartCheck.Checked)
                {
                    PatcherCore.LaunchShareX(dir, AppendLog);
                }
            }
            catch (Exception ex)
            {
                AppendLog("Error: " + ex.Message);
            }
            finally
            {
                RefreshStatus();
            }
        }

        private void OnLaunchClick()
        {
            try
            {
                PatcherCore.LaunchShareX(_pathBox.Text.Trim(), AppendLog);
                RefreshStatus();
            }
            catch (Exception ex)
            {
                AppendLog("Error: " + ex.Message);
            }
        }

        private void AppendLog(string message)
        {
            if (_logBox.TextLength > 0) _logBox.AppendText(Environment.NewLine);
            _logBox.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + message);
        }

        private static Bitmap CreateCombinedEmblem(Icon sharexIcon, int size)
        {
            var bmp = new Bitmap(size, size);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
                g.Clear(Color.Transparent);

                // ShareX logo (top-left, slightly inset so badge fits cleanly)
                if (sharexIcon != null)
                {
                    int logoSize = size - 8;
                    using (var iconBmp = new Icon(sharexIcon, 48, 48).ToBitmap())
                    {
                        g.DrawImage(iconBmp, 0, 0, logoSize, logoSize);
                    }
                }

                // Win keycap badge anchored at bottom-right
                int badgeSize = 20;
                int bx = size - badgeSize - 1;
                int by = size - badgeSize - 1;

                using (var cutPath = CreateRoundedRect(new RectangleF(bx - 2, by - 2, badgeSize + 4, badgeSize + 4), 5f))
                using (var cutBrush = new SolidBrush(BgPanel))
                {
                    g.FillPath(cutBrush, cutPath);
                }

                using (var path = CreateRoundedRect(new RectangleF(bx, by, badgeSize, badgeSize), 4f))
                using (var bg = new SolidBrush(BgControl))
                using (var border = new Pen(AccentBlue, 1.3f))
                {
                    g.FillPath(bg, path);
                    g.DrawPath(border, path);
                }

                float pad = 5.2f;
                float gap = 1.6f;
                float cell = (badgeSize - pad * 2f - gap) / 2f;
                using (var paneBrush = new SolidBrush(AccentBlue))
                {
                    g.FillRectangle(paneBrush, bx + pad, by + pad, cell, cell);
                    g.FillRectangle(paneBrush, bx + pad + cell + gap, by + pad, cell, cell);
                    g.FillRectangle(paneBrush, bx + pad, by + pad + cell + gap, cell, cell);
                    g.FillRectangle(paneBrush, bx + pad + cell + gap, by + pad + cell + gap, cell, cell);
                }
            }
            return bmp;
        }

        private static GraphicsPath CreateRoundedRect(RectangleF rect, float radius)
        {
            float d = radius * 2f;
            var path = new GraphicsPath();
            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        private static Icon LoadEmbeddedIcon()
        {
            try
            {
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("ShareX_Icon.ico"))
                {
                    if (s != null) return new Icon(s);
                }
            }
            catch { }
            return null;
        }
    }
}
