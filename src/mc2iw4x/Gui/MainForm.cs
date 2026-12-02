using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Mc2Iw4x.Models;
using Mc2Iw4x.Nbt;
using Mc2Iw4x.Pipeline;

namespace Mc2Iw4x.Gui
{
    public sealed class MainForm : Form
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private readonly TextBox _txtIw4xDir = new TextBox();
        private readonly TextBox _txtMcJar = new TextBox();
        private readonly TextBox _txtTemplate = new TextBox();
        private readonly TextBox _txtMapName = new TextBox();
        private readonly TextBox _txtDisplayName = new TextBox();
        private readonly TextBox _txtDescription = new TextBox();
        private readonly NumericUpDown _numScale = new NumericUpDown();
        private readonly ComboBox _cmbBiome = new ComboBox();
        private readonly ComboBox _cmbWeather = new ComboBox();
        private readonly ComboBox _cmbSky = new ComboBox();
        private readonly ComboBox _cmbFactions = new ComboBox();
        private readonly Panel _biomeSwatch = new Panel();
        private readonly Panel _weatherSwatch = new Panel();
        private readonly CheckBox _chkCompile = new CheckBox();
        private readonly CheckBox _chkClean = new CheckBox();
        private readonly CheckBox _chkTeamZones = new CheckBox();
        private readonly CheckBox _chkMirrorX = new CheckBox();
        private readonly CheckBox _chkRedstone = new CheckBox();
        private readonly CheckBox _chkCmdBlocks = new CheckBox();

        private readonly DataGridView _gridPlacements = new DataGridView();
        private readonly Panel _worldSelBanner = new Panel();
        private readonly Label _lblWorldSel = new Label();
        private WorldRegionSelection _worldSelection;
        private string _lastAutoMapName = "mp_minecraft_map";
        private readonly RichTextBox _txtLog = new RichTextBox();
        private readonly GradientProgressBar _progress = new GradientProgressBar();
        private readonly Label _lblStatusBadge = new Label();
        private readonly Button _btnBuild = new Button();
        private readonly Button _btnCancel = new Button();
        private readonly Button _btnOpenOut = new Button();

        private CancellationTokenSource _cts;

        // Vibrant Minecraft x IW4x Dark Palette
        private static readonly Color BgDark       = Color.FromArgb(18, 22, 33);
        private static readonly Color BgCard       = Color.FromArgb(26, 32, 48);
        private static readonly Color BgCardBorder = Color.FromArgb(46, 56, 82);
        private static readonly Color BgInput      = Color.FromArgb(35, 43, 64);
        private static readonly Color BgLog        = Color.FromArgb(13, 16, 25);
        private static readonly Color FgLight      = Color.FromArgb(236, 241, 250);
        private static readonly Color FgMuted      = Color.FromArgb(156, 170, 198);

        private static readonly Color Emerald      = Color.FromArgb(46, 204, 113);
        private static readonly Color EmeraldDark  = Color.FromArgb(30, 168, 92);
        private static readonly Color Diamond      = Color.FromArgb(56, 189, 248);
        private static readonly Color DiamondDark  = Color.FromArgb(14, 136, 210);
        private static readonly Color Gold         = Color.FromArgb(245, 168, 36);
        private static readonly Color Amethyst     = Color.FromArgb(168, 85, 247);
        private static readonly Color AmethystDark = Color.FromArgb(126, 58, 206);
        private static readonly Color Redstone     = Color.FromArgb(244, 63, 94);
        private static readonly Color RedstoneDark = Color.FromArgb(190, 42, 68);

        public MainForm()
        {
            Text = "mc2iw4x — Minecraft World & NBT to IW4x Map Porter";
            Size = new Size(1160, 770);
            MinimumSize = new Size(980, 660);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = BgDark;
            ForeColor = FgLight;
            Font = new Font("Segoe UI", 9.5f);
            AllowDrop = true;
            DoubleBuffered = true;

            try { Icon = CreateMinecraftBlockIcon(); } catch { }

            DragEnter += OnFilesDragEnter;
            DragDrop += OnFilesDragDrop;
            HandleCreated += (s, e) => EnableDarkTitleBar();

            BuildUi();
            LoadDefaults();
        }

        private void EnableDarkTitleBar()
        {
            try
            {
                int val = 1;
                DwmSetWindowAttribute(Handle, 20, ref val, sizeof(int));
            }
            catch { }
        }

        private static Icon CreateMinecraftBlockIcon()
        {
            using (var bmp = new Bitmap(32, 32, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                DrawMiniGrassCube(g, 2, 2, 28);
                IntPtr hIcon = bmp.GetHicon();
                return Icon.FromHandle(hIcon);
            }
        }

        private static void DrawMiniGrassCube(Graphics g, float x, float y, float s)
        {
            float cx = x + s * 0.5f;
            float topY = y + s * 0.08f;
            float midY = y + s * 0.34f;
            float ctrY = y + s * 0.54f;
            float botY = y + s * 0.94f;
            float lx = x + s * 0.10f;
            float rx = x + s * 0.90f;

            // Top vibrant grass diamond
            PointF[] top = { new PointF(cx, topY), new PointF(rx, midY), new PointF(cx, ctrY), new PointF(lx, midY) };
            using (var br = new LinearGradientBrush(new PointF(cx, topY), new PointF(cx, ctrY), Color.FromArgb(110, 231, 102), Color.FromArgb(46, 190, 92)))
                g.FillPolygon(br, top);

            // Left dirt face
            PointF[] left = { new PointF(lx, midY), new PointF(cx, ctrY), new PointF(cx, botY), new PointF(lx, botY - (ctrY - midY)) };
            using (var br = new SolidBrush(Color.FromArgb(134, 92, 58)))
                g.FillPolygon(br, left);
            // Left grass overhang lip
            PointF[] leftGrass = { new PointF(lx, midY), new PointF(cx, ctrY), new PointF(cx, ctrY + s * 0.13f), new PointF(lx, midY + s * 0.13f) };
            using (var br = new SolidBrush(Color.FromArgb(62, 184, 88)))
                g.FillPolygon(br, leftGrass);

            // Right shaded dirt face
            PointF[] right = { new PointF(cx, ctrY), new PointF(rx, midY), new PointF(rx, botY - (ctrY - midY)), new PointF(cx, botY) };
            using (var br = new SolidBrush(Color.FromArgb(104, 68, 42)))
                g.FillPolygon(br, right);
            // Right shaded grass lip
            PointF[] rightGrass = { new PointF(cx, ctrY), new PointF(rx, midY), new PointF(rx, midY + s * 0.13f), new PointF(cx, ctrY + s * 0.13f) };
            using (var br = new SolidBrush(Color.FromArgb(44, 152, 74)))
                g.FillPolygon(br, rightGrass);

            // Crisp diamond highlight outline
            using (var pen = new Pen(Color.FromArgb(150, 255, 255, 255), 1.0f))
                g.DrawPolygon(pen, top);
        }

        private void BuildUi()
        {
            // Colorful gradient top banner with pixel-art grass block emblem & tri-color title
            var topBar = new Panel { Dock = DockStyle.Top, Height = 58, Padding = new Padding(14, 10, 14, 10) };
            topBar.Paint += (s, e) =>
            {
                var r = topBar.ClientRectangle;
                if (r.Width <= 0 || r.Height <= 0) return;
                using (var bg = new LinearGradientBrush(r, Color.FromArgb(18, 42, 46), Color.FromArgb(36, 26, 58), 0f))
                    e.Graphics.FillRectangle(bg, r);

                // Vibrant 3px bottom accent stripe (Emerald -> Diamond -> Amethyst -> Gold)
                var stripe = new Rectangle(0, r.Height - 3, r.Width, 3);
                using (var sb = new LinearGradientBrush(stripe, Emerald, Gold, 0f))
                {
                    var cb = new ColorBlend(4)
                    {
                        Colors = new[] { Emerald, Diamond, Amethyst, Gold },
                        Positions = new[] { 0f, 0.36f, 0.70f, 1f }
                    };
                    sb.InterpolationColors = cb;
                    e.Graphics.FillRectangle(sb, stripe);
                }

                // Draw crisp isometric grass block emblem
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                DrawMiniGrassCube(e.Graphics, 14, 10, 34);

                // Multi-colored crisp title "mc2iw4x"
                using (var fnt = new Font("Segoe UI", 15f, FontStyle.Bold))
                using (var bEm = new SolidBrush(Color.FromArgb(88, 232, 138)))
                using (var bGo = new SolidBrush(Gold))
                using (var bDi = new SolidBrush(Diamond))
                {
                    float tx = 56f, ty = 12f;
                    e.Graphics.DrawString("mc", fnt, bEm, tx, ty);
                    tx += e.Graphics.MeasureString("mc", fnt, 200, StringFormat.GenericTypographic).Width;
                    e.Graphics.DrawString("2", fnt, bGo, tx, ty);
                    tx += e.Graphics.MeasureString("2", fnt, 200, StringFormat.GenericTypographic).Width;
                    e.Graphics.DrawString("iw4x", fnt, bDi, tx, ty);
                }
            };

            var lblSub = new Label
            {
                Text = "Minecraft World Chunks / Structure (.nbt / .mcfunction)  →  IW4x Multiplayer Map Porter",
                ForeColor = Color.FromArgb(192, 210, 234),
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(156, 20),
                Font = new Font("Segoe UI", 9.2f)
            };

            var topBtns = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = false,
                FlowDirection = FlowDirection.RightToLeft,
                BackColor = Color.Transparent,
                Padding = new Padding(0, 3, 2, 0)
            };

            var btnSavePreset = MakeButton("Save Preset...", 116, Color.FromArgb(44, 56, 86), Gold);
            btnSavePreset.Margin = new Padding(6, 0, 0, 0);
            btnSavePreset.Click += (s, e) => SavePresetDialog();

            var btnLoadPreset = MakeButton("Load Preset...", 116, Color.FromArgb(44, 56, 86), Diamond);
            btnLoadPreset.Margin = new Padding(0);
            btnLoadPreset.Click += (s, e) => LoadPresetDialog();

            topBtns.Controls.Add(btnSavePreset);
            topBtns.Controls.Add(btnLoadPreset);

            topBar.Controls.Add(lblSub);
            topBar.Controls.Add(topBtns);

            // Main split container
            var split = new SplitContainer
            {
                Dock = DockStyle.Fill,
                SplitterWidth = 6,
                BackColor = BgDark
            };

            // Left panel: scrollable colorful section cards
            var leftScroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(10, 10, 10, 14), BackColor = BgDark };
            int y = 10;

            // Card 1: Paths & Tools (Diamond Cyan)
            y = AddCard(leftScroll, "Paths & Tools", Diamond, y, card =>
            {
                int cy = 34;
                cy = AddPathRow(card, "IW4x Directory:", _txtIw4xDir, cy, () => BrowseFolder(_txtIw4xDir), Diamond);
                cy = AddPathRow(card, "Minecraft JAR:", _txtMcJar, cy, () => BrowseFile(_txtMcJar, "Minecraft Client JAR (*.jar)|*.jar"), Diamond);
                cy = AddLabeledRow(card, "Template Zone:", _txtTemplate, cy);
                return cy + 6;
            });

            // Card 2: Map Metadata (Gold)
            y = AddCard(leftScroll, "Map Metadata", Gold, y, card =>
            {
                int cy = 34;
                cy = AddLabeledRow(card, "Map ID (mp_*):", _txtMapName, cy);
                cy = AddLabeledRow(card, "Display Name:", _txtDisplayName, cy);
                cy = AddLabeledRow(card, "Description:", _txtDescription, cy);
                _numScale.Minimum = 16; _numScale.Maximum = 72; _numScale.DecimalPlaces = 1; _numScale.Increment = 2; _numScale.Value = 36;
                StyleControl(_numScale);
                cy = AddLabeledRow(card, "Units / Block:", _numScale, cy);
                return cy + 6;
            });

            // Card 3: Atmosphere & Factions (Amethyst Purple)
            y = AddCard(leftScroll, "Atmosphere & Factions", Amethyst, y, card =>
            {
                int cy = 34;
                _cmbBiome.DropDownStyle = ComboBoxStyle.DropDownList;
                _cmbBiome.Items.AddRange(new object[] { "Snowy Taiga", "Plains", "Forest", "Desert", "Jungle" });
                _cmbBiome.SelectedIndexChanged += (s, e) => UpdateAtmosphereSwatches();
                cy = AddComboWithSwatch(card, "Biome Tint:", _cmbBiome, _biomeSwatch, cy);

                _cmbWeather.DropDownStyle = ComboBoxStyle.DropDownList;
                _cmbWeather.Items.AddRange(new object[] { "Snow (Derail)", "Rain (Underpass)", "Overcast Fog", "Clear Day", "Indoor / Dungeon", "None (No FX/Fog)" });
                _cmbWeather.SelectedIndexChanged += (s, e) => UpdateAtmosphereSwatches();
                cy = AddComboWithSwatch(card, "Weather / FX:", _cmbWeather, _weatherSwatch, cy);

                _cmbSky.DropDownStyle = ComboBoxStyle.DropDownList;
                foreach (var sp in MapBuildConfig.SkyPresets) _cmbSky.Items.Add(sp.Label);
                cy = AddLabeledRow(card, "Skybox:", _cmbSky, cy);

                _cmbFactions.DropDownStyle = ComboBoxStyle.DropDownList;
                foreach (var fp in MapBuildConfig.FactionPresets) _cmbFactions.Items.Add(fp.Label);
                cy = AddLabeledRow(card, "Factions:", _cmbFactions, cy);
                return cy + 6;
            });

            // Card 4: Build & Feature Options (Redstone Coral)
            y = AddCard(leftScroll, "Build & Feature Options", Redstone, y, card =>
            {
                int cy = 34;
                cy = AddStyledCheck(card, _chkCompile, "Compile & install fastfiles via IW4x ZoneBuilder", cy, Emerald);
                cy = AddStyledCheck(card, _chkClean, "Clean temporary build folders after compiling", cy, FgLight);
                cy = AddStyledCheck(card, _chkTeamZones, "Enable useteamzones (loads IW4x faction fastfiles)", cy, FgLight);
                cy = AddStyledCheck(card, _chkMirrorX, "Mirror map horizontally (X axis)", cy, FgLight);
                cy = AddStyledCheck(card, _chkRedstone, "Enable interactive redstone (buttons, plates, doors, pistons)", cy, Color.FromArgb(255, 138, 152));
                cy = AddStyledCheck(card, _chkCmdBlocks, "Enable command blocks (particles, sounds, /say, /setblock)", cy, Color.FromArgb(250, 204, 108));
                return cy + 6;
            });

            split.Panel1.Controls.Add(leftScroll);

            // Right panel: placements grid on top, colorful build log + actions on bottom
            var rightSplit = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Horizontal,
                SplitterWidth = 6,
                BackColor = BgDark
            };
            Load += (s, e) =>
            {
                try
                {
                    split.Panel1MinSize = 400;
                    split.Panel2MinSize = 440;
                    split.SplitterDistance = 438;
                    rightSplit.Panel1MinSize = 190;
                    rightSplit.Panel2MinSize = 200;
                    rightSplit.SplitterDistance = Math.Max(195, Math.Min(rightSplit.Height - 220, 290));
                }
                catch { }
            };

            // Top right: NBT placements card
            var placePanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10, 10, 12, 6), BackColor = BgDark };
            var placeCard = CreateCardShell(Diamond);
            placeCard.Dock = DockStyle.Fill;
            placeCard.Padding = new Padding(12, 10, 12, 10);

            var placeTop = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 38, FlowDirection = FlowDirection.LeftToRight, BackColor = BgCard };

            var btnWorldExplorer = MakeButton("Browse MC World...", 156, EmeraldDark, Emerald);
            btnWorldExplorer.Font = new Font("Segoe UI", 9.1f, FontStyle.Bold);
            btnWorldExplorer.Click += (s, e) => OpenWorldExplorerDialog();

            var btnAddNbt = MakeButton("+ Add .nbt", 104, DiamondDark);
            btnAddNbt.Font = new Font("Segoe UI", 9.1f, FontStyle.Bold);
            btnAddNbt.Click += (s, e) => AddNbtFilesDialog();

            var btnImportMcFn = MakeButton("Import .mcfunction", 140, AmethystDark);
            btnImportMcFn.Font = new Font("Segoe UI", 9.1f, FontStyle.Bold);
            btnImportMcFn.Click += (s, e) => ImportMcFunctionDialog();

            var btnRemove = MakeButton("Remove", 78, BgInput, Redstone);
            btnRemove.Click += (s, e) => RemoveSelectedPlacements();

            var btnClear = MakeButton("Clear", 60, BgInput, Gold);
            btnClear.Click += (s, e) =>
            {
                _gridPlacements.Rows.Clear();
                ClearWorldSelection();
            };

            placeTop.Controls.AddRange(new Control[] { btnWorldExplorer, btnAddNbt, btnImportMcFn, btnRemove, btnClear });

            var lblHint = new Label
            {
                Text = "Browse a Minecraft save to pick chunks visually, or drag & drop .nbt, .mcfunction, or .json presets anywhere onto this window.",
                Dock = DockStyle.Top,
                Height = 22,
                ForeColor = FgMuted,
                BackColor = BgCard,
                Font = new Font("Segoe UI", 8.5f)
            };

            // Active Minecraft World Chunk Selection banner (shown when exporting straight from a world save)
            _worldSelBanner.Dock = DockStyle.Top;
            _worldSelBanner.Height = 56;
            _worldSelBanner.BackColor = Color.FromArgb(20, 48, 42);
            _worldSelBanner.Padding = new Padding(10, 6, 8, 6);
            _worldSelBanner.Visible = false;
            _worldSelBanner.Paint += (s, e) =>
            {
                var r = _worldSelBanner.ClientRectangle;
                if (r.Width <= 1 || r.Height <= 1) return;
                using (var pen = new Pen(Emerald, 1))
                    e.Graphics.DrawRectangle(pen, 0, 0, r.Width - 1, r.Height - 1);
                using (var br = new SolidBrush(Emerald))
                    e.Graphics.FillRectangle(br, 0, 0, 4, r.Height);
            };

            var worldBannerBtns = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                Width = 176,
                FlowDirection = FlowDirection.RightToLeft,
                BackColor = Color.Transparent,
                Padding = new Padding(0, 6, 0, 0)
            };
            var btnClearWorld = MakeButton("Clear", 60, BgInput, Redstone);
            btnClearWorld.Height = 28;
            btnClearWorld.Click += (s, e) => ClearWorldSelection();
            var btnEditWorld = MakeButton("Edit Chunks...", 102, EmeraldDark, Emerald);
            btnEditWorld.Height = 28;
            btnEditWorld.Font = new Font("Segoe UI", 8.6f, FontStyle.Bold);
            btnEditWorld.Click += (s, e) => OpenWorldExplorerDialog();
            worldBannerBtns.Controls.AddRange(new Control[] { btnClearWorld, btnEditWorld });

            _lblWorldSel.Dock = DockStyle.Fill;
            _lblWorldSel.ForeColor = Color.FromArgb(216, 252, 232);
            _lblWorldSel.BackColor = Color.Transparent;
            _lblWorldSel.Font = new Font("Segoe UI", 8.9f, FontStyle.Bold);
            _lblWorldSel.TextAlign = ContentAlignment.MiddleLeft;
            _worldSelBanner.Controls.Add(_lblWorldSel);
            _worldSelBanner.Controls.Add(worldBannerBtns);

            _gridPlacements.Dock = DockStyle.Fill;
            _gridPlacements.BackgroundColor = BgLog;
            _gridPlacements.BorderStyle = BorderStyle.FixedSingle;
            _gridPlacements.AllowUserToAddRows = false;
            _gridPlacements.RowHeadersVisible = false;
            _gridPlacements.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            _gridPlacements.EnableHeadersVisualStyles = false;
            _gridPlacements.ColumnHeadersHeight = 28;
            _gridPlacements.RowTemplate.Height = 26;
            _gridPlacements.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(30, 39, 60);
            _gridPlacements.ColumnHeadersDefaultCellStyle.ForeColor = Diamond;
            _gridPlacements.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            _gridPlacements.DefaultCellStyle.BackColor = Color.FromArgb(20, 25, 38);
            _gridPlacements.DefaultCellStyle.ForeColor = FgLight;
            _gridPlacements.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(24, 30, 46);
            _gridPlacements.DefaultCellStyle.SelectionBackColor = Color.FromArgb(32, 92, 148);
            _gridPlacements.DefaultCellStyle.SelectionForeColor = Color.White;
            _gridPlacements.GridColor = Color.FromArgb(44, 54, 78);
            _gridPlacements.Columns.Add(new DataGridViewTextBoxColumn { Name = "File", HeaderText = "NBT File Path", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
            _gridPlacements.Columns.Add(new DataGridViewTextBoxColumn { Name = "X", HeaderText = "Offset X", Width = 70 });
            _gridPlacements.Columns.Add(new DataGridViewTextBoxColumn { Name = "Y", HeaderText = "Offset Y", Width = 70 });
            _gridPlacements.Columns.Add(new DataGridViewTextBoxColumn { Name = "Z", HeaderText = "Offset Z", Width = 70 });

            placeCard.Controls.Add(_gridPlacements);
            placeCard.Controls.Add(_worldSelBanner);
            placeCard.Controls.Add(lblHint);
            placeCard.Controls.Add(placeTop);
            placePanel.Controls.Add(placeCard);
            rightSplit.Panel1.Controls.Add(placePanel);

            // Bottom right: colorful log card + build action bar
            var logPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10, 6, 12, 10), BackColor = BgDark };
            var logCard = CreateCardShell(Emerald);
            logCard.Dock = DockStyle.Fill;
            logCard.Padding = new Padding(12, 8, 12, 10);

            var logHdr = new Panel { Dock = DockStyle.Top, Height = 26, BackColor = BgCard };
            var lblLog = new Label
            {
                Text = "Build Output",
                AutoSize = true,
                Location = new Point(0, 3),
                ForeColor = Emerald,
                BackColor = BgCard,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
            };
            _lblStatusBadge.Text = "READY";
            _lblStatusBadge.AutoSize = true;
            _lblStatusBadge.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _lblStatusBadge.Font = new Font("Segoe UI", 8f, FontStyle.Bold);
            _lblStatusBadge.BackColor = Color.FromArgb(24, 64, 48);
            _lblStatusBadge.ForeColor = Emerald;
            _lblStatusBadge.Padding = new Padding(7, 2, 7, 2);
            _lblStatusBadge.Location = new Point(logHdr.Width - 68, 2);
            logHdr.Controls.Add(lblLog);
            logHdr.Controls.Add(_lblStatusBadge);

            _txtLog.Dock = DockStyle.Fill;
            _txtLog.ReadOnly = true;
            _txtLog.BackColor = BgLog;
            _txtLog.ForeColor = Color.FromArgb(226, 232, 240);
            _txtLog.BorderStyle = BorderStyle.FixedSingle;
            _txtLog.Font = new Font("Consolas", 9.2f);
            _txtLog.WordWrap = false;

            var bottomBar = new Panel { Dock = DockStyle.Bottom, Height = 68, Padding = new Padding(0, 8, 0, 0), BackColor = BgCard };
            _progress.Dock = DockStyle.Top;
            _progress.Height = 14;

            var btnFlow = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 40, FlowDirection = FlowDirection.RightToLeft, BackColor = BgCard, Padding = new Padding(0, 4, 0, 0) };

            StyleButton(_btnBuild, "▶  Build && Install Map", 190, 34, EmeraldDark, Emerald);
            _btnBuild.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            _btnBuild.Click += async (s, e) => await RunBuildAsync();

            StyleButton(_btnCancel, "Cancel", 88, 34, RedstoneDark, Redstone);
            _btnCancel.Enabled = false;
            _btnCancel.Click += (s, e) => _cts?.Cancel();

            StyleButton(_btnOpenOut, "Open usermaps", 126, 34, BgInput, Gold);
            _btnOpenOut.Click += (s, e) =>
            {
                string dir = Path.Combine(_txtIw4xDir.Text.Trim(), "usermaps");
                if (Directory.Exists(dir)) Process.Start(new ProcessStartInfo("explorer.exe", dir) { UseShellExecute = true });
            };

            btnFlow.Controls.AddRange(new Control[] { _btnBuild, _btnCancel, _btnOpenOut });
            bottomBar.Controls.Add(_progress);
            bottomBar.Controls.Add(btnFlow);

            logCard.Controls.Add(_txtLog);
            logCard.Controls.Add(logHdr);
            logCard.Controls.Add(bottomBar);
            logPanel.Controls.Add(logCard);
            rightSplit.Panel2.Controls.Add(logPanel);

            split.Panel2.Controls.Add(rightSplit);
            Controls.Add(split);
            Controls.Add(topBar);
        }

        private Panel CreateCardShell(Color accent)
        {
            var card = new Panel { BackColor = BgCard };
            card.Paint += (s, e) =>
            {
                var r = card.ClientRectangle;
                if (r.Width <= 1 || r.Height <= 1) return;
                using (var border = new Pen(BgCardBorder, 1))
                    e.Graphics.DrawRectangle(border, 0, 0, r.Width - 1, r.Height - 1);
                using (var bar = new SolidBrush(accent))
                    e.Graphics.FillRectangle(bar, 0, 0, 4, r.Height);
            };
            return card;
        }

        private int AddCard(Panel host, string title, Color accent, int y, Func<Panel, int> populate)
        {
            var card = CreateCardShell(accent);
            card.Location = new Point(10, y);
            card.Width = 396;
            card.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

            // Colored dot + section header
            var dot = new Panel { Size = new Size(8, 8), Location = new Point(14, 13), BackColor = accent };
            var lbl = new Label
            {
                Text = title,
                Location = new Point(28, 8),
                AutoSize = true,
                Font = new Font("Segoe UI", 9.8f, FontStyle.Bold),
                ForeColor = accent,
                BackColor = BgCard
            };
            card.Controls.Add(dot);
            card.Controls.Add(lbl);

            int h = populate(card);
            card.Height = h;
            host.Controls.Add(card);
            return y + h + 10;
        }

        private static Color Lighten(Color c, int delta) => Color.FromArgb(
            c.A,
            Math.Max(0, Math.Min(255, c.R + delta)),
            Math.Max(0, Math.Min(255, c.G + delta)),
            Math.Max(0, Math.Min(255, c.B + delta)));

        private static void StyleButton(Button b, string text, int width, int height, Color bg, Color? borderCol = null)
        {
            b.Text = text;
            b.Width = width;
            b.Height = height;
            b.FlatStyle = FlatStyle.Flat;
            b.BackColor = bg;
            b.ForeColor = Color.White;
            b.Cursor = Cursors.Hand;
            b.Margin = new Padding(0, 0, 6, 0);
            b.FlatAppearance.BorderSize = borderCol.HasValue ? 1 : 0;
            if (borderCol.HasValue) b.FlatAppearance.BorderColor = borderCol.Value;
            b.FlatAppearance.MouseOverBackColor = Lighten(bg, 22);
            b.FlatAppearance.MouseDownBackColor = Lighten(bg, -16);
        }

        private static Button MakeButton(string text, int width, Color bg, Color? borderCol = null)
        {
            var b = new Button();
            StyleButton(b, text, width, 30, bg, borderCol);
            return b;
        }

        private static void StyleControl(Control c)
        {
            c.BackColor = BgInput;
            c.ForeColor = FgLight;
            if (c is TextBox tb) tb.BorderStyle = BorderStyle.FixedSingle;
            if (c is ComboBox cb) cb.FlatStyle = FlatStyle.Flat;
        }

        private int AddLabeledRow(Panel card, string label, Control input, int y)
        {
            card.Controls.Add(new Label { Text = label, Location = new Point(14, y + 3), Width = 112, ForeColor = FgMuted, BackColor = BgCard });
            input.Location = new Point(128, y);
            input.Width = 252;
            input.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            StyleControl(input);
            card.Controls.Add(input);
            return y + 30;
        }

        private int AddComboWithSwatch(Panel card, string label, ComboBox cmb, Panel swatch, int y)
        {
            card.Controls.Add(new Label { Text = label, Location = new Point(14, y + 3), Width = 112, ForeColor = FgMuted, BackColor = BgCard });
            cmb.Location = new Point(128, y);
            cmb.Width = 224;
            cmb.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            StyleControl(cmb);
            swatch.Location = new Point(358, y + 2);
            swatch.Size = new Size(22, 20);
            swatch.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            swatch.BorderStyle = BorderStyle.FixedSingle;
            card.Controls.Add(cmb);
            card.Controls.Add(swatch);
            return y + 30;
        }

        private int AddPathRow(Panel card, string label, TextBox txt, int y, Action onBrowse, Color accent)
        {
            card.Controls.Add(new Label { Text = label, Location = new Point(14, y + 3), Width = 112, ForeColor = FgMuted, BackColor = BgCard });
            txt.Location = new Point(128, y);
            txt.Width = 212;
            txt.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            StyleControl(txt);
            var btn = MakeButton("...", 34, BgInput, accent);
            btn.Location = new Point(346, y - 1);
            btn.Height = 25;
            btn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btn.Click += (s, e) => onBrowse();
            card.Controls.Add(txt);
            card.Controls.Add(btn);
            return y + 30;
        }

        private int AddStyledCheck(Panel card, CheckBox chk, string text, int y, Color fg)
        {
            chk.Text = text;
            chk.AutoSize = true;
            chk.Location = new Point(14, y);
            chk.ForeColor = fg;
            chk.BackColor = BgCard;
            chk.Cursor = Cursors.Hand;
            card.Controls.Add(chk);
            return y + 25;
        }

        private void UpdateAtmosphereSwatches()
        {
            switch (_cmbBiome.SelectedItem?.ToString())
            {
                case "Snowy Taiga": _biomeSwatch.BackColor = Color.FromArgb(128, 198, 232); break;
                case "Plains":      _biomeSwatch.BackColor = Color.FromArgb(145, 189, 89); break;
                case "Forest":      _biomeSwatch.BackColor = Color.FromArgb(95, 186, 86); break;
                case "Desert":      _biomeSwatch.BackColor = Color.FromArgb(219, 194, 96); break;
                case "Jungle":      _biomeSwatch.BackColor = Color.FromArgb(72, 210, 72); break;
                default:            _biomeSwatch.BackColor = Emerald; break;
            }
            switch (_cmbWeather.SelectedItem?.ToString())
            {
                case "Snow (Derail)":    _weatherSwatch.BackColor = Color.FromArgb(210, 236, 255); break;
                case "Rain (Underpass)": _weatherSwatch.BackColor = Color.FromArgb(74, 134, 216); break;
                case "Overcast Fog":     _weatherSwatch.BackColor = Color.FromArgb(148, 163, 184); break;
                case "Clear Day":        _weatherSwatch.BackColor = Color.FromArgb(250, 204, 21); break;
                case "Indoor / Dungeon": _weatherSwatch.BackColor = Color.FromArgb(139, 92, 246); break;
                default:                 _weatherSwatch.BackColor = Color.FromArgb(71, 85, 105); break;
            }
        }

        private void SetStatusBadge(string text, Color fg, Color bg)
        {
            if (InvokeRequired) { BeginInvoke(new Action(() => SetStatusBadge(text, fg, bg))); return; }
            _lblStatusBadge.Text = text;
            _lblStatusBadge.ForeColor = fg;
            _lblStatusBadge.BackColor = bg;
        }

        private void LoadDefaults()
        {
            var cfg = new MapBuildConfig
            {
                Iw4xDir = MapBuildConfig.DetectDefaultIw4xDir(),
                MinecraftJarPath = MapBuildConfig.DetectLatestMinecraftJar()
            };
            ApplyConfigToUi(cfg);
            AppendLog("Ready. Click 'Browse MC World...' to pick chunks directly from a Minecraft save, or drag & drop .nbt / .mcfunction files.");
        }

        private void ApplyConfigToUi(MapBuildConfig cfg)
        {
            _txtIw4xDir.Text = cfg.Iw4xDir ?? "";
            _txtMcJar.Text = cfg.MinecraftJarPath ?? "";
            _txtTemplate.Text = cfg.TemplateZone ?? "mp_penton";
            _txtMapName.Text = cfg.MapName ?? "mp_minecraft_map";
            _txtDisplayName.Text = cfg.DisplayName ?? "Minecraft Map";
            _txtDescription.Text = cfg.Description ?? "";
            _numScale.Value = (decimal)Math.Max(16f, Math.Min(72f, cfg.BlockScale));
            _cmbBiome.SelectedItem = _cmbBiome.Items.Contains(cfg.BiomePreset) ? cfg.BiomePreset : "Snowy Taiga";
            _cmbWeather.SelectedItem = _cmbWeather.Items.Contains(cfg.WeatherPreset) ? cfg.WeatherPreset : "Snow (Derail)";
            _cmbSky.SelectedItem = _cmbSky.Items.Contains(cfg.SkyPreset) ? cfg.SkyPreset : "Auto (From Weather)";
            int fIdx = 0;
            for (int fi = 0; fi < MapBuildConfig.FactionPresets.Length; fi++)
                if (MapBuildConfig.FactionPresets[fi].Allies == cfg.AlliesChar && MapBuildConfig.FactionPresets[fi].Axis == cfg.AxisChar) { fIdx = fi; break; }
            _cmbFactions.SelectedIndex = fIdx;
            _chkCompile.Checked = cfg.CompileWithZoneBuilder;
            _chkClean.Checked = cfg.CleanTempFiles;
            _chkTeamZones.Checked = cfg.UseTeamZones;
            _chkMirrorX.Checked = cfg.MirrorX;
            _chkRedstone.Checked = cfg.EnableRedstone;
            _chkCmdBlocks.Checked = cfg.EnableCommandBlocks;
            UpdateAtmosphereSwatches();

            _worldSelection = cfg.WorldSelection;
            UpdateWorldSelectionBanner();

            _gridPlacements.Rows.Clear();
            foreach (var pl in cfg.Placements)
                _gridPlacements.Rows.Add(pl.FilePath, pl.OffsetX, pl.OffsetY, pl.OffsetZ);
        }

        private MapBuildConfig ReadConfigFromUi()
        {
            var cfg = new MapBuildConfig
            {
                Iw4xDir = _txtIw4xDir.Text.Trim(),
                MinecraftJarPath = _txtMcJar.Text.Trim(),
                TemplateZone = _txtTemplate.Text.Trim(),
                MapName = MapBuildConfig.SanitizeMapName(_txtMapName.Text),
                DisplayName = _txtDisplayName.Text.Trim(),
                Description = _txtDescription.Text.Trim(),
                BlockScale = (float)_numScale.Value,
                BiomePreset = _cmbBiome.SelectedItem?.ToString() ?? "Snowy Taiga",
                CompileWithZoneBuilder = _chkCompile.Checked,
                CleanTempFiles = _chkClean.Checked,
                UseTeamZones = _chkTeamZones.Checked,
                MirrorX = _chkMirrorX.Checked,
                EnableRedstone = _chkRedstone.Checked,
                EnableCommandBlocks = _chkCmdBlocks.Checked,
                WorldSelection = _worldSelection
            };
            cfg.ApplyWeatherPreset(_cmbWeather.SelectedItem?.ToString() ?? "Snow (Derail)");
            cfg.ApplySkyPreset(_cmbSky.SelectedItem?.ToString() ?? "Auto (From Weather)");

            int selF = Math.Max(0, Math.Min(MapBuildConfig.FactionPresets.Length - 1, _cmbFactions.SelectedIndex));
            cfg.AlliesChar = MapBuildConfig.FactionPresets[selF].Allies;
            cfg.AxisChar = MapBuildConfig.FactionPresets[selF].Axis;

            foreach (DataGridViewRow row in _gridPlacements.Rows)
            {
                string path = row.Cells[0].Value?.ToString()?.Trim();
                if (string.IsNullOrEmpty(path)) continue;
                int.TryParse(row.Cells[1].Value?.ToString(), out int ox);
                int.TryParse(row.Cells[2].Value?.ToString(), out int oy);
                int.TryParse(row.Cells[3].Value?.ToString(), out int oz);
                cfg.Placements.Add(new StructurePlacement { FilePath = path, OffsetX = ox, OffsetY = oy, OffsetZ = oz });
            }
            return cfg;
        }

        private void OnFilesDragEnter(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy;
        }

        private void OnFilesDragDrop(object sender, DragEventArgs e)
        {
            if (!(e.Data.GetData(DataFormats.FileDrop) is string[] files)) return;
            foreach (string f in files)
            {
                if (f.EndsWith(".mcfunction", StringComparison.OrdinalIgnoreCase))
                    ImportMcFunctionFile(f);
                else if (f.EndsWith(".nbt", StringComparison.OrdinalIgnoreCase))
                {
                    ClearWorldSelection();
                    _gridPlacements.Rows.Add(f, 0, 0, 0);
                    AutoSuggestMapName(Path.GetFileNameWithoutExtension(f));
                }
                else if (f.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                {
                    try { ApplyConfigToUi(MapBuildConfig.LoadJson(f)); AppendLog("Loaded preset: " + f); }
                    catch (Exception ex) { AppendLog("[ERROR] Failed to load JSON: " + ex.Message); }
                }
            }
        }

        private void AutoSuggestMapName(string stem)
        {
            if ((_txtMapName.Text == "mp_minecraft_map" || _txtMapName.Text == _lastAutoMapName) && !string.IsNullOrWhiteSpace(stem))
            {
                string clean = stem.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9').Trim();
                if (clean.Length == 0) clean = stem.Trim();
                string sanitized = MapBuildConfig.SanitizeMapName(clean);
                _txtMapName.Text = sanitized;
                _lastAutoMapName = sanitized;
                _txtDisplayName.Text = char.ToUpperInvariant(clean[0]) + clean.Substring(1);
            }
        }

        private void OpenWorldExplorerDialog()
        {
            using (var dlg = new WorldExplorerForm(_worldSelection))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK || dlg.ResultSelection == null) return;
                _worldSelection = dlg.ResultSelection;
                _gridPlacements.Rows.Clear();
                UpdateWorldSelectionBanner();
                AutoSuggestMapName(_worldSelection.WorldName);
                AppendLog($"Selected world '{_worldSelection.WorldName}' ({_worldSelection.DimensionLabel}): chunks X[{_worldSelection.ChunkMinX}..{_worldSelection.ChunkMaxX}] Z[{_worldSelection.ChunkMinZ}..{_worldSelection.ChunkMaxZ}] ({_worldSelection.BlockWidth}×{_worldSelection.BlockDepth} blocks).");

                if (dlg.BuildImmediately && _btnBuild.Enabled)
                    _ = RunBuildAsync();
            }
        }

        private void ClearWorldSelection()
        {
            _worldSelection = null;
            UpdateWorldSelectionBanner();
        }

        private void UpdateWorldSelectionBanner()
        {
            if (_worldSelection != null && !string.IsNullOrWhiteSpace(_worldSelection.RegionDir))
            {
                string yDesc = _worldSelection.AutoTrimY
                    ? $"Y {_worldSelection.MinY}..{_worldSelection.MaxY} (auto-trim)"
                    : $"Y {_worldSelection.MinY}..{_worldSelection.MaxY}";
                _lblWorldSel.Text =
                    $"WORLD SOURCE: {_worldSelection.WorldName}  •  {_worldSelection.DimensionLabel}\n" +
                    $"Chunks X[{_worldSelection.ChunkMinX}..{_worldSelection.ChunkMaxX}] Z[{_worldSelection.ChunkMinZ}..{_worldSelection.ChunkMaxZ}]  ({(_worldSelection.ChunkWidth * _worldSelection.ChunkDepth)} chunks, {_worldSelection.BlockWidth}×{_worldSelection.BlockDepth} blocks, {yDesc})";
                _worldSelBanner.Visible = true;
            }
            else
            {
                _worldSelBanner.Visible = false;
            }
        }

        private void AddNbtFilesDialog()
        {
            using (var dlg = new OpenFileDialog { Filter = "Minecraft Structure (*.nbt)|*.nbt", Multiselect = true })
            {
                if (dlg.ShowDialog() != DialogResult.OK) return;
                ClearWorldSelection();
                foreach (string f in dlg.FileNames)
                {
                    _gridPlacements.Rows.Add(f, 0, 0, 0);
                    AutoSuggestMapName(Path.GetFileNameWithoutExtension(f));
                }
            }
        }

        private void ImportMcFunctionDialog()
        {
            using (var dlg = new OpenFileDialog { Filter = "Minecraft Function (*.mcfunction)|*.mcfunction" })
            {
                if (dlg.ShowDialog() == DialogResult.OK) ImportMcFunctionFile(dlg.FileName);
            }
        }

        private void ImportMcFunctionFile(string fnPath)
        {
            string nbtDir = Path.GetDirectoryName(fnPath);
            using (var fbd = new FolderBrowserDialog { Description = "Select folder containing the .nbt structure files", SelectedPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads") })
            {
                if (fbd.ShowDialog() == DialogResult.OK) nbtDir = fbd.SelectedPath;
            }
            var parsed = McFunctionParser.Parse(fnPath, nbtDir);
            if (parsed.Count == 0)
            {
                AppendLog("[WARN] No structure_block placements found in " + Path.GetFileName(fnPath));
                return;
            }
            ClearWorldSelection();
            _gridPlacements.Rows.Clear();
            foreach (var p in parsed) _gridPlacements.Rows.Add(p.FilePath, p.OffsetX, p.OffsetY, p.OffsetZ);
            AutoSuggestMapName(Path.GetFileNameWithoutExtension(parsed[0].FilePath));
            AppendLog($"Imported {parsed.Count} structure placements from {Path.GetFileName(fnPath)}");
        }

        private void RemoveSelectedPlacements()
        {
            foreach (DataGridViewRow r in _gridPlacements.SelectedRows)
                if (!r.IsNewRow) _gridPlacements.Rows.Remove(r);
        }

        private void LoadPresetDialog()
        {
            using (var dlg = new OpenFileDialog { Filter = "mc2iw4x Preset (*.mc2iw4x.json;*.json)|*.mc2iw4x.json;*.json" })
            {
                if (dlg.ShowDialog() != DialogResult.OK) return;
                ApplyConfigToUi(MapBuildConfig.LoadJson(dlg.FileName));
                AppendLog("Loaded preset: " + dlg.FileName);
            }
        }

        private void SavePresetDialog()
        {
            using (var dlg = new SaveFileDialog { Filter = "mc2iw4x Preset (*.mc2iw4x.json;*.json)|*.mc2iw4x.json;*.json", FileName = MapBuildConfig.SanitizeMapName(_txtMapName.Text) + ".mc2iw4x.json" })
            {
                if (dlg.ShowDialog() != DialogResult.OK) return;
                ReadConfigFromUi().SaveJson(dlg.FileName);
                AppendLog("Saved preset: " + dlg.FileName);
            }
        }

        private static void BrowseFolder(TextBox target)
        {
            using (var dlg = new FolderBrowserDialog { SelectedPath = Directory.Exists(target.Text) ? target.Text : "" })
                if (dlg.ShowDialog() == DialogResult.OK) target.Text = dlg.SelectedPath;
        }

        private static void BrowseFile(TextBox target, string filter)
        {
            using (var dlg = new OpenFileDialog { Filter = filter })
                if (dlg.ShowDialog() == DialogResult.OK) target.Text = dlg.FileName;
        }

        private void AppendLog(string line)
        {
            if (InvokeRequired) { BeginInvoke(new Action<string>(AppendLog), line); return; }
            _txtLog.SelectionStart = _txtLog.TextLength;
            _txtLog.SelectionLength = 0;

            _txtLog.SelectionColor = Color.FromArgb(100, 116, 148);
            _txtLog.AppendText($"[{DateTime.Now:HH:mm:ss}] ");

            Color lineCol = Color.FromArgb(218, 228, 242);
            if (line.Contains("[ERROR]")) lineCol = Color.FromArgb(251, 113, 133);
            else if (line.Contains("[WARN]")) lineCol = Gold;
            else if (line.Contains("SUCCESS!") || line.StartsWith("===")) lineCol = Color.FromArgb(74, 222, 128);
            else if (line.StartsWith("[") && line.Contains("/6]")) lineCol = Diamond;
            else if (line.StartsWith("> ")) lineCol = Color.FromArgb(192, 132, 252);
            else if (line.StartsWith("  [ZB]")) lineCol = Color.FromArgb(148, 197, 232);

            _txtLog.SelectionColor = lineCol;
            _txtLog.AppendText(line + Environment.NewLine);
            _txtLog.ScrollToCaret();
        }

        private void SetProgress(int pct)
        {
            if (InvokeRequired) { BeginInvoke(new Action<int>(SetProgress), pct); return; }
            _progress.Value = Math.Max(0, Math.Min(100, pct));
        }

        private async Task RunBuildAsync()
        {
            var cfg = ReadConfigFromUi();
            _txtLog.Clear();
            SetProgress(0);
            SetStatusBadge("BUILDING...", Diamond, Color.FromArgb(20, 52, 82));
            _btnBuild.Enabled = false;
            _btnCancel.Enabled = true;
            _cts = new CancellationTokenSource();

            try
            {
                var pipeline = new MapPortPipeline();
                await Task.Run(() => pipeline.Run(cfg, AppendLog, SetProgress, _cts.Token), _cts.Token);
                SetStatusBadge("DONE", Emerald, Color.FromArgb(24, 64, 48));
                MessageBox.Show($"Successfully built '{cfg.MapName}'!\n\nLaunch IW4x and run: /map {cfg.MapName}", "mc2iw4x", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (OperationCanceledException)
            {
                SetStatusBadge("CANCELLED", Gold, Color.FromArgb(72, 54, 18));
                AppendLog("Build cancelled by user.");
            }
            catch (Exception ex)
            {
                SetStatusBadge("ERROR", Redstone, Color.FromArgb(76, 22, 34));
                AppendLog("[ERROR] " + ex.Message);
                MessageBox.Show(ex.Message, "mc2iw4x Build Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                _btnBuild.Enabled = true;
                _btnCancel.Enabled = false;
                _cts?.Dispose();
                _cts = null;
            }
        }

        private sealed class GradientProgressBar : Control
        {
            private int _val;
            public int Value
            {
                get => _val;
                set { int nv = Math.Max(0, Math.Min(100, value)); if (nv != _val) { _val = nv; Invalidate(); } }
            }

            public GradientProgressBar()
            {
                DoubleBuffered = true;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var r = ClientRectangle;
                if (r.Width <= 2 || r.Height <= 2) return;

                using (var bg = new SolidBrush(Color.FromArgb(16, 20, 32)))
                    g.FillRectangle(bg, r);
                using (var pen = new Pen(Color.FromArgb(48, 60, 88), 1))
                    g.DrawRectangle(pen, 0, 0, r.Width - 1, r.Height - 1);

                int fillW = (int)Math.Round((r.Width - 2) * (_val / 100.0));
                if (fillW > 0)
                {
                    var fr = new Rectangle(1, 1, fillW, r.Height - 2);
                    using (var br = new LinearGradientBrush(new Rectangle(1, 1, Math.Max(2, r.Width - 2), r.Height - 2), Emerald, Diamond, 0f))
                        g.FillRectangle(br, fr);
                }

                if (_val > 0)
                {
                    using (var fnt = new Font("Segoe UI", 7.5f, FontStyle.Bold))
                    using (var tb = new SolidBrush(Color.White))
                    {
                        string txt = $"{_val}%";
                        var sz = g.MeasureString(txt, fnt);
                        g.DrawString(txt, fnt, tb, (r.Width - sz.Width) * 0.5f, (r.Height - sz.Height) * 0.5f);
                    }
                }
            }
        }
    }
}
