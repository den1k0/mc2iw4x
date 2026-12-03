using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Mc2Iw4x.Models;
using Mc2Iw4x.Nbt;

namespace Mc2Iw4x.Gui
{
    public sealed class WorldExplorerForm : Form
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        public WorldRegionSelection ResultSelection { get; private set; }
        public bool BuildImmediately { get; private set; }

        private readonly TextBox _txtSavesDir = new TextBox();
        private readonly ListBox _lstWorlds = new ListBox();
        private readonly ComboBox _cmbDim = new ComboBox();
        private readonly NumericUpDown _numMinY = new NumericUpDown();
        private readonly NumericUpDown _numMaxY = new NumericUpDown();
        private readonly CheckBox _chkAutoTrimY = new CheckBox();
        private readonly Label _lblSelInfo = new Label();
        private readonly Label _lblSelWarn = new Label();
        private readonly Label _lblHover = new Label();
        private readonly Button _btnPortNow = new Button();
        private readonly Button _btnUse = new Button();
        private readonly ChunkMapCanvas _canvas = new ChunkMapCanvas();

        private readonly Dictionary<string, Image> _worldIcons = new Dictionary<string, Image>(StringComparer.OrdinalIgnoreCase);
        private List<MinecraftSaveInfo> _saves = new List<MinecraftSaveInfo>();
        private MinecraftSaveInfo _curSave;
        private WorldDimensionInfo _curDim;

        private static readonly Color BgDark       = Color.FromArgb(18, 22, 33);
        private static readonly Color BgCard       = Color.FromArgb(26, 32, 48);
        private static readonly Color BgCardBorder = Color.FromArgb(46, 56, 82);
        private static readonly Color BgInput      = Color.FromArgb(35, 43, 64);
        private static readonly Color FgLight      = Color.FromArgb(236, 241, 250);
        private static readonly Color FgMuted      = Color.FromArgb(156, 170, 198);
        private static readonly Color Emerald      = Color.FromArgb(46, 204, 113);
        private static readonly Color EmeraldDark  = Color.FromArgb(30, 168, 92);
        private static readonly Color Diamond      = Color.FromArgb(56, 189, 248);
        private static readonly Color DiamondDark  = Color.FromArgb(14, 136, 210);
        private static readonly Color Gold         = Color.FromArgb(245, 168, 36);
        private static readonly Color Amethyst     = Color.FromArgb(168, 85, 247);
        private static readonly Color Redstone     = Color.FromArgb(244, 63, 94);

        public WorldExplorerForm(WorldRegionSelection existing = null)
        {
            Text = "mc2iw4x — Minecraft World & Chunk Explorer";
            Size = new Size(1180, 760);
            MinimumSize = new Size(920, 620);
            StartPosition = FormStartPosition.CenterParent;
            BackColor = BgDark;
            ForeColor = FgLight;
            Font = new Font("Segoe UI", 9.3f);
            DoubleBuffered = true;

            HandleCreated += (s, e) =>
            {
                try { int v = 1; DwmSetWindowAttribute(Handle, 20, ref v, sizeof(int)); } catch { }
            };

            BuildUi();

            string initialSaves = AnvilWorldReader.DetectDefaultSavesDir();
            if (existing != null && !string.IsNullOrEmpty(existing.WorldDir) && Directory.Exists(Path.GetDirectoryName(existing.WorldDir)))
                initialSaves = Path.GetDirectoryName(existing.WorldDir);

            _txtSavesDir.Text = initialSaves;
            ReloadSavesList(existing);
        }

        private void BuildUi()
        {
            // Top gradient header
            var topBar = new Panel { Dock = DockStyle.Top, Height = 52 };
            topBar.Paint += (s, e) =>
            {
                var r = topBar.ClientRectangle;
                if (r.Width <= 0 || r.Height <= 0) return;
                using (var bg = new LinearGradientBrush(r, Color.FromArgb(18, 42, 46), Color.FromArgb(36, 26, 58), 0f))
                    e.Graphics.FillRectangle(bg, r);
                var stripe = new Rectangle(0, r.Height - 3, r.Width, 3);
                using (var sb = new LinearGradientBrush(stripe, Emerald, Gold, 0f))
                {
                    sb.InterpolationColors = new ColorBlend(4)
                    {
                        Colors = new[] { Emerald, Diamond, Amethyst, Gold },
                        Positions = new[] { 0f, 0.36f, 0.70f, 1f }
                    };
                    e.Graphics.FillRectangle(sb, stripe);
                }
            };
            topBar.Controls.Add(new Label
            {
                Text = "Minecraft World & Chunk Explorer",
                ForeColor = Diamond,
                BackColor = Color.Transparent,
                Font = new Font("Segoe UI", 12.5f, FontStyle.Bold),
                AutoSize = true,
                Location = new Point(14, 7)
            });
            topBar.Controls.Add(new Label
            {
                Text = "Left-drag: Select Chunks   •   Right-drag / Middle-drag: Pan Map   •   Mouse Wheel: Zoom",
                ForeColor = Color.FromArgb(196, 212, 236),
                BackColor = Color.Transparent,
                Font = new Font("Segoe UI", 8.6f),
                AutoSize = true,
                Location = new Point(16, 30)
            });

            // Bottom action bar (properly docked so buttons never drift off-screen)
            var botBar = new Panel { Dock = DockStyle.Bottom, Height = 54, BackColor = BgCard, Padding = new Padding(12, 9, 12, 9) };
            botBar.Paint += (s, e) =>
            {
                using (var p = new Pen(BgCardBorder, 1))
                    e.Graphics.DrawLine(p, 0, 0, botBar.Width, 0);
            };

            var botBtns = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = false,
                FlowDirection = FlowDirection.RightToLeft,
                BackColor = BgCard,
                Padding = new Padding(8, 0, 0, 0)
            };

            StyleBtn(_btnPortNow, "▶  Port to IW4x Map", 184, 34, EmeraldDark, Emerald);
            _btnPortNow.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            _btnPortNow.Margin = new Padding(8, 0, 0, 0);
            _btnPortNow.Click += (s, e) => AcceptSelection(buildImmediately: true);

            StyleBtn(_btnUse, "Use Chunks (Configure)", 172, 34, DiamondDark, Diamond);
            _btnUse.Font = new Font("Segoe UI", 9.1f, FontStyle.Bold);
            _btnUse.Margin = new Padding(8, 0, 0, 0);
            _btnUse.Click += (s, e) => AcceptSelection(buildImmediately: false);

            var btnCancel = MakeBtn("Cancel", 86, BgInput, Redstone);
            btnCancel.Height = 34;
            btnCancel.Margin = new Padding(0);
            btnCancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };

            SetActionButtonsEnabled(false);

            botBtns.Controls.Add(_btnPortNow);
            botBtns.Controls.Add(_btnUse);
            botBtns.Controls.Add(btnCancel);

            _lblHover.Text = "Left-click & drag on the map to select chunks to port.";
            _lblHover.ForeColor = FgMuted;
            _lblHover.BackColor = BgCard;
            _lblHover.Dock = DockStyle.Fill;
            _lblHover.TextAlign = ContentAlignment.MiddleLeft;
            _lblHover.AutoEllipsis = true;
            _lblHover.Font = new Font("Consolas", 9.0f);

            botBar.Controls.Add(_lblHover);
            botBar.Controls.Add(botBtns);

            // Left sidebar: saves + dimension + selection info (strictly docked so nothing overlaps)
            var left = new Panel { Dock = DockStyle.Left, Width = 324, BackColor = BgDark, Padding = new Padding(10, 8, 10, 10) };

            var savesHdr = new Panel { Dock = DockStyle.Top, Height = 58, BackColor = BgDark };
            var lblSaves = new Label { Text = "Minecraft Saves Folder", ForeColor = Diamond, Font = new Font("Segoe UI", 9.2f, FontStyle.Bold), Location = new Point(0, 2), AutoSize = true };
            _txtSavesDir.Location = new Point(0, 24); _txtSavesDir.Width = 262;
            _txtSavesDir.BackColor = BgInput; _txtSavesDir.ForeColor = FgLight; _txtSavesDir.BorderStyle = BorderStyle.FixedSingle;
            var btnBrowse = MakeBtn("...", 36, BgInput, Diamond);
            btnBrowse.Location = new Point(268, 23); btnBrowse.Height = 25;
            btnBrowse.Click += (s, e) =>
            {
                using (var fbd = new FolderBrowserDialog { SelectedPath = Directory.Exists(_txtSavesDir.Text) ? _txtSavesDir.Text : "" })
                {
                    if (fbd.ShowDialog() == DialogResult.OK)
                    {
                        _txtSavesDir.Text = fbd.SelectedPath;
                        ReloadSavesList(null);
                    }
                }
            };
            savesHdr.Controls.AddRange(new Control[] { lblSaves, _txtSavesDir, btnBrowse });

            // Worlds ListBox (owner-drawn cards with world icon!)
            var listWrap = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 0, 0, 8), BackColor = BgDark };
            _lstWorlds.Dock = DockStyle.Fill;
            _lstWorlds.IntegralHeight = false;
            _lstWorlds.BackColor = BgCard;
            _lstWorlds.ForeColor = FgLight;
            _lstWorlds.BorderStyle = BorderStyle.FixedSingle;
            _lstWorlds.DrawMode = DrawMode.OwnerDrawFixed;
            _lstWorlds.ItemHeight = 48;
            _lstWorlds.DrawItem += DrawWorldListItem;
            _lstWorlds.SelectedIndexChanged += (s, e) => OnWorldSelected();
            listWrap.Controls.Add(_lstWorlds);

            // Bottom card in left sidebar: Dimension + Y Range + Selection info
            var infoCard = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 264,
                BackColor = BgCard,
                Padding = new Padding(10)
            };
            infoCard.Paint += (s, e) =>
            {
                using (var pen = new Pen(BgCardBorder, 1))
                    e.Graphics.DrawRectangle(pen, 0, 0, infoCard.Width - 1, infoCard.Height - 1);
                using (var br = new SolidBrush(Amethyst))
                    e.Graphics.FillRectangle(br, 0, 0, 4, infoCard.Height);
            };

            infoCard.Controls.Add(new Label { Text = "Dimension:", ForeColor = Amethyst, Font = new Font("Segoe UI", 9f, FontStyle.Bold), Location = new Point(12, 8), AutoSize = true });
            _cmbDim.Location = new Point(12, 28); _cmbDim.Width = 278;
            _cmbDim.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbDim.FlatStyle = FlatStyle.Flat;
            _cmbDim.BackColor = BgInput; _cmbDim.ForeColor = FgLight;
            _cmbDim.SelectedIndexChanged += (s, e) => OnDimensionSelected();
            infoCard.Controls.Add(_cmbDim);

            infoCard.Controls.Add(new Label { Text = "Y Range:", ForeColor = Gold, Font = new Font("Segoe UI", 9f, FontStyle.Bold), Location = new Point(12, 62), AutoSize = true });
            _numMinY.Location = new Point(78, 60); _numMinY.Width = 68;
            _numMinY.Minimum = -64; _numMinY.Maximum = 320; _numMinY.Value = -64;
            _numMinY.BackColor = BgInput; _numMinY.ForeColor = FgLight;
            infoCard.Controls.Add(_numMinY);

            infoCard.Controls.Add(new Label { Text = "to", ForeColor = FgMuted, Location = new Point(150, 63), AutoSize = true });
            _numMaxY.Location = new Point(170, 60); _numMaxY.Width = 68;
            _numMaxY.Minimum = -64; _numMaxY.Maximum = 320; _numMaxY.Value = 320;
            _numMaxY.BackColor = BgInput; _numMaxY.ForeColor = FgLight;
            infoCard.Controls.Add(_numMaxY);

            _chkAutoTrimY.Text = "Auto-trim empty void & sky air (recommended)";
            _chkAutoTrimY.Checked = true;
            _chkAutoTrimY.AutoSize = true;
            _chkAutoTrimY.ForeColor = FgLight;
            _chkAutoTrimY.BackColor = BgCard;
            _chkAutoTrimY.Location = new Point(12, 88);
            infoCard.Controls.Add(_chkAutoTrimY);

            _lblSelInfo.Location = new Point(12, 114);
            _lblSelInfo.Size = new Size(278, 64);
            _lblSelInfo.ForeColor = FgLight;
            _lblSelInfo.BackColor = Color.FromArgb(19, 24, 38);
            _lblSelInfo.BorderStyle = BorderStyle.FixedSingle;
            _lblSelInfo.Padding = new Padding(6, 5, 6, 5);
            _lblSelInfo.Font = new Font("Consolas", 8.6f);
            _lblSelInfo.Text = "No chunks selected.\nLeft-click & drag on the map.";
            infoCard.Controls.Add(_lblSelInfo);

            _lblSelWarn.Location = new Point(12, 182);
            _lblSelWarn.Size = new Size(278, 34);
            _lblSelWarn.ForeColor = Gold;
            _lblSelWarn.BackColor = BgCard;
            _lblSelWarn.Font = new Font("Segoe UI", 8.3f, FontStyle.Bold);
            _lblSelWarn.Text = "";
            infoCard.Controls.Add(_lblSelWarn);

            var btnSpawn = MakeBtn("Spawn", 86, BgInput, Gold);
            btnSpawn.Location = new Point(12, 222); btnSpawn.Height = 28;
            btnSpawn.Click += (s, e) => { if (_curSave != null) _canvas.CenterOnBlock(_curSave.SpawnX, _curSave.SpawnZ, 28f); };

            var btnFit = MakeBtn("Fit World", 92, BgInput, Diamond);
            btnFit.Location = new Point(104, 222); btnFit.Height = 28;
            btnFit.Click += (s, e) => _canvas.FitWorld();

            var btnClr = MakeBtn("Clear", 88, BgInput, Redstone);
            btnClr.Location = new Point(202, 222); btnClr.Height = 28;
            btnClr.Click += (s, e) => { _canvas.ClearSelection(); UpdateSelectionLabels(); };

            infoCard.Controls.AddRange(new Control[] { btnSpawn, btnFit, btnClr });

            left.Controls.Add(listWrap);
            left.Controls.Add(infoCard);
            left.Controls.Add(savesHdr);

            // Right map panel
            var mapHost = new Panel { Dock = DockStyle.Fill, BackColor = BgDark, Padding = new Padding(0, 10, 10, 10) };
            _canvas.Dock = DockStyle.Fill;
            _canvas.HoverChanged += (bx, by, bz, cx, cz, zoomPct, loaded, total) =>
            {
                string yStr = by.HasValue ? by.Value.ToString() : "--";
                _lblHover.Text = $"Block (X: {bx}, Y: {yStr}, Z: {bz})  |  Chunk ({cx}, {cz})  |  Zoom {zoomPct}%  |  Tiles {loaded}/{total}";
            };
            _canvas.SelectionChanged += () => UpdateSelectionLabels();
            mapHost.Controls.Add(_canvas);

            Controls.Add(mapHost);
            Controls.Add(left);
            Controls.Add(botBar);
            Controls.Add(topBar);
        }

        private void DrawWorldListItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= _saves.Count) return;
            var sv = _saves[e.Index];
            bool sel = (e.State & DrawItemState.Selected) != 0;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            using (var bg = new SolidBrush(sel ? Color.FromArgb(26, 62, 74) : (e.Index % 2 == 0 ? BgCard : Color.FromArgb(22, 28, 42))))
                g.FillRectangle(bg, e.Bounds);

            if (sel)
            {
                using (var bar = new SolidBrush(Emerald))
                    g.FillRectangle(bar, e.Bounds.X, e.Bounds.Y, 4, e.Bounds.Height);
            }

            // World icon thumbnail (36x36)
            var iconRect = new Rectangle(e.Bounds.X + 10, e.Bounds.Y + 6, 36, 36);
            if (!string.IsNullOrEmpty(sv.IconPath) && _worldIcons.TryGetValue(sv.IconPath, out var img))
            {
                g.DrawImage(img, iconRect);
            }
            else
            {
                using (var fb = new LinearGradientBrush(iconRect, Color.FromArgb(62, 184, 88), Color.FromArgb(92, 62, 42), 90f))
                    g.FillRectangle(fb, iconRect);
            }
            using (var border = new Pen(sel ? Emerald : BgCardBorder, 1))
                g.DrawRectangle(border, iconRect);

            // Title & subtitle
            using (var fTitle = new Font("Segoe UI", 9.5f, FontStyle.Bold))
            using (var fSub = new Font("Segoe UI", 8f))
            using (var bTitle = new SolidBrush(sel ? Color.White : FgLight))
            using (var bSub = new SolidBrush(sel ? Diamond : FgMuted))
            {
                int tx = e.Bounds.X + 54;
                g.DrawString(sv.WorldName, fTitle, bTitle, new RectangleF(tx, e.Bounds.Y + 6, e.Bounds.Width - 60, 18));
                int totalReg = sv.Dimensions.Sum(d => d.RegionFileCount);
                string sub = $"{sv.Dimensions.Count} dim • {totalReg} region(s) • {sv.LastModified:yyyy-MM-dd}";
                g.DrawString(sub, fSub, bSub, new RectangleF(tx, e.Bounds.Y + 26, e.Bounds.Width - 60, 16));
            }
        }

        private void ReloadSavesList(WorldRegionSelection preselect)
        {
            foreach (var img in _worldIcons.Values) img.Dispose();
            _worldIcons.Clear();
            _saves = AnvilWorldReader.DiscoverSaves(_txtSavesDir.Text.Trim());

            foreach (var sv in _saves)
            {
                if (!string.IsNullOrEmpty(sv.IconPath))
                {
                    try
                    {
                        using (var fs = new FileStream(sv.IconPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                            _worldIcons[sv.IconPath] = Image.FromStream(fs);
                    }
                    catch { }
                }
            }

            _lstWorlds.BeginUpdate();
            _lstWorlds.Items.Clear();
            foreach (var sv in _saves) _lstWorlds.Items.Add(sv.WorldName);
            _lstWorlds.EndUpdate();

            int selectIdx = 0;
            if (preselect != null && !string.IsNullOrEmpty(preselect.WorldDir))
            {
                for (int i = 0; i < _saves.Count; i++)
                    if (string.Equals(_saves[i].WorldDir, preselect.WorldDir, StringComparison.OrdinalIgnoreCase))
                    { selectIdx = i; break; }
            }

            if (_saves.Count > 0)
            {
                _lstWorlds.SelectedIndex = selectIdx;
                if (preselect != null && _curSave != null && string.Equals(_curSave.WorldDir, preselect.WorldDir, StringComparison.OrdinalIgnoreCase))
                {
                    for (int di = 0; di < _curSave.Dimensions.Count; di++)
                        if (string.Equals(_curSave.Dimensions[di].RegionDir, preselect.RegionDir, StringComparison.OrdinalIgnoreCase))
                        { _cmbDim.SelectedIndex = di; break; }
                    _numMinY.Value = Math.Max(-64, Math.Min(320, preselect.MinY));
                    _numMaxY.Value = Math.Max(-64, Math.Min(320, preselect.MaxY));
                    _chkAutoTrimY.Checked = preselect.AutoTrimY;
                    _canvas.SetSelection(preselect.ChunkMinX, preselect.ChunkMinZ, preselect.ChunkMaxX, preselect.ChunkMaxZ);
                    UpdateSelectionLabels();
                }
            }
            else
            {
                _curSave = null;
                _curDim = null;
                _cmbDim.Items.Clear();
                _canvas.LoadDimension(null, 0, 0);
                UpdateSelectionLabels();
            }
        }

        private void OnWorldSelected()
        {
            if (_lstWorlds.SelectedIndex < 0 || _lstWorlds.SelectedIndex >= _saves.Count) return;
            _curSave = _saves[_lstWorlds.SelectedIndex];
            _cmbDim.Items.Clear();
            foreach (var d in _curSave.Dimensions) _cmbDim.Items.Add(d);
            if (_cmbDim.Items.Count > 0) _cmbDim.SelectedIndex = 0;
        }

        private void OnDimensionSelected()
        {
            if (_curSave == null || _cmbDim.SelectedIndex < 0 || _cmbDim.SelectedIndex >= _curSave.Dimensions.Count) return;
            _curDim = _curSave.Dimensions[_cmbDim.SelectedIndex];
            _canvas.LoadDimension(_curDim.RegionDir, _curSave.SpawnX, _curSave.SpawnZ);
            UpdateSelectionLabels();
        }

        private void SetActionButtonsEnabled(bool enabled)
        {
            _btnPortNow.Enabled = enabled;
            _btnUse.Enabled = enabled;
            _btnPortNow.BackColor = enabled ? EmeraldDark : Color.FromArgb(34, 42, 58);
            _btnPortNow.ForeColor = enabled ? Color.White : Color.FromArgb(120, 134, 158);
            _btnPortNow.FlatAppearance.BorderColor = enabled ? Emerald : BgCardBorder;
            _btnUse.BackColor = enabled ? DiamondDark : Color.FromArgb(34, 42, 58);
            _btnUse.ForeColor = enabled ? Color.White : Color.FromArgb(120, 134, 158);
            _btnUse.FlatAppearance.BorderColor = enabled ? Diamond : BgCardBorder;
        }

        private void UpdateSelectionLabels()
        {
            if (!_canvas.HasSelection || _curDim == null)
            {
                _lblSelInfo.Text = "No chunks selected.\nLeft-click & drag on the map.";
                _lblSelWarn.Text = "";
                SetActionButtonsEnabled(false);
                return;
            }
            int cx0 = _canvas.SelMinX, cx1 = _canvas.SelMaxX;
            int cz0 = _canvas.SelMinZ, cz1 = _canvas.SelMaxZ;
            int cw = cx1 - cx0 + 1, cd = cz1 - cz0 + 1;
            int bw = cw * 16, bd = cd * 16;
            _lblSelInfo.Text = $"Chunks: [{cx0}..{cx1}] x [{cz0}..{cz1}] ({cw * cd})\nBlocks: X [{cx0 * 16}..{cx1 * 16 + 15}]\n        Z [{cz0 * 16}..{cz1 * 16 + 15}] ({bw}x{bd})";

            if (bw > 512 || bd > 512)
            {
                _lblSelWarn.ForeColor = Redstone;
                _lblSelWarn.Text = "Selection too large (max 512x512 blocks / 32x32 chunks).";
                SetActionButtonsEnabled(false);
            }
            else if (bw > 240 || bd > 240)
            {
                _lblSelWarn.ForeColor = Gold;
                _lblSelWarn.Text = "Large selection (>240 blocks). May take longer or hit IW4x limits.";
                SetActionButtonsEnabled(true);
            }
            else
            {
                _lblSelWarn.ForeColor = Emerald;
                _lblSelWarn.Text = "Great size for an IW4x multiplayer map!";
                SetActionButtonsEnabled(true);
            }
        }

        private void AcceptSelection(bool buildImmediately)
        {
            if (_curSave == null || _curDim == null || !_canvas.HasSelection) return;
            BuildImmediately = buildImmediately;
            ResultSelection = new WorldRegionSelection
            {
                WorldDir = _curSave.WorldDir,
                WorldName = _curSave.WorldName,
                RegionDir = _curDim.RegionDir,
                EntitiesDir = _curDim.EntitiesDir,
                DimensionLabel = _curDim.Label,
                ChunkMinX = _canvas.SelMinX,
                ChunkMaxX = _canvas.SelMaxX,
                ChunkMinZ = _canvas.SelMinZ,
                ChunkMaxZ = _canvas.SelMaxZ,
                MinY = (int)_numMinY.Value,
                MaxY = (int)_numMaxY.Value,
                AutoTrimY = _chkAutoTrimY.Checked
            };
            DialogResult = DialogResult.OK;
            Close();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _canvas.StopLoader();
            foreach (var img in _worldIcons.Values) img.Dispose();
            _worldIcons.Clear();
            base.OnFormClosed(e);
        }

        private static Color Lighten(Color c, int d) => Color.FromArgb(c.A, Math.Max(0, Math.Min(255, c.R + d)), Math.Max(0, Math.Min(255, c.G + d)), Math.Max(0, Math.Min(255, c.B + d)));

        private static void StyleBtn(Button b, string text, int w, int h, Color bg, Color border)
        {
            b.Text = text; b.Width = w; b.Height = h;
            b.FlatStyle = FlatStyle.Flat; b.BackColor = bg; b.ForeColor = Color.White; b.Cursor = Cursors.Hand;
            b.FlatAppearance.BorderSize = 1; b.FlatAppearance.BorderColor = border;
            b.FlatAppearance.MouseOverBackColor = Lighten(bg, 22);
            b.FlatAppearance.MouseDownBackColor = Lighten(bg, -14);
        }

        private static Button MakeBtn(string text, int w, Color bg, Color border)
        {
            var b = new Button();
            StyleBtn(b, text, w, 30, bg, border);
            return b;
        }

        private sealed class ChunkMapCanvas : Control
        {
            public event Action<int, int?, int, int, int, int, int, int> HoverChanged;
            public event Action SelectionChanged;

            public bool HasSelection { get; private set; }
            public int SelMinX { get; private set; }
            public int SelMaxX { get; private set; }
            public int SelMinZ { get; private set; }
            public int SelMaxZ { get; private set; }

            private string _regionDir;
            private HashSet<(int cx, int cz)> _existingChunks = new HashSet<(int cx, int cz)>();
            private readonly ConcurrentDictionary<(int cx, int cz), Bitmap> _tileCache = new ConcurrentDictionary<(int cx, int cz), Bitmap>();
            private readonly ConcurrentDictionary<(int cx, int cz), short[]> _heightCache = new ConcurrentDictionary<(int cx, int cz), short[]>();
            private readonly ConcurrentDictionary<(int cx, int cz), byte> _queued = new ConcurrentDictionary<(int cx, int cz), byte>();
            private CancellationTokenSource _loaderCts;

            private bool _hasHover;
            private int _hoverBx, _hoverBz, _hoverCx, _hoverCz;
            private int? _hoverBy;

            private float _camX = 0f; // Center in chunk coordinates
            private float _camZ = 0f;
            private float _pxPerChunk = 24f;
            private int _spawnX, _spawnZ;

            private bool _isPanning, _isSelecting;
            private Point _panStartMouse;
            private float _panStartCamX, _panStartCamZ;
            private int _selAnchorX, _selAnchorZ;

            public ChunkMapCanvas()
            {
                DoubleBuffered = true;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
                BackColor = Color.FromArgb(12, 15, 24);
                Cursor = Cursors.Cross;
            }

            public void StopLoader()
            {
                _loaderCts?.Cancel();
                _loaderCts?.Dispose();
                _loaderCts = null;
                foreach (var bmp in _tileCache.Values) bmp?.Dispose();
                _tileCache.Clear();
                _heightCache.Clear();
                _queued.Clear();
                _hasHover = false;
            }

            public void LoadDimension(string regionDir, int spawnX, int spawnZ)
            {
                StopLoader();
                _regionDir = regionDir;
                _spawnX = spawnX;
                _spawnZ = spawnZ;
                HasSelection = false;
                _existingChunks = string.IsNullOrEmpty(regionDir)
                    ? new HashSet<(int, int)>()
                    : AnvilWorldReader.ScanExistingChunks(regionDir);

                if (_existingChunks.Count > 0)
                {
                    int spCx = (int)Math.Floor(spawnX / 16.0), spCz = (int)Math.Floor(spawnZ / 16.0);
                    if (_existingChunks.Contains((spCx, spCz)))
                    {
                        _camX = spCx + 0.5f;
                        _camZ = spCz + 0.5f;
                        _pxPerChunk = 28f;
                    }
                    else FitWorld();
                    StartBackgroundLoader();
                }
                else
                {
                    _camX = 0; _camZ = 0; _pxPerChunk = 24f;
                }
                Invalidate();
            }

            public void CenterOnBlock(int bx, int bz, float zoomPx)
            {
                _camX = bx / 16f;
                _camZ = bz / 16f;
                _pxPerChunk = Math.Max(4f, Math.Min(96f, zoomPx));
                Invalidate();
            }

            public void FitWorld()
            {
                if (_existingChunks.Count == 0) return;
                int minX = int.MaxValue, maxX = int.MinValue, minZ = int.MaxValue, maxZ = int.MinValue;
                foreach (var c in _existingChunks)
                {
                    if (c.cx < minX) minX = c.cx; if (c.cx > maxX) maxX = c.cx;
                    if (c.cz < minZ) minZ = c.cz; if (c.cz > maxZ) maxZ = c.cz;
                }
                _camX = (minX + maxX + 1) * 0.5f;
                _camZ = (minZ + maxZ + 1) * 0.5f;
                int spanX = Math.Max(1, maxX - minX + 2);
                int spanZ = Math.Max(1, maxZ - minZ + 2);
                float availW = Math.Max(100, Width - 40);
                float availH = Math.Max(100, Height - 40);
                _pxPerChunk = Math.Max(4f, Math.Min(48f, Math.Min(availW / spanX, availH / spanZ)));
                Invalidate();
            }

            public void ClearSelection()
            {
                HasSelection = false;
                Invalidate();
            }

            public void SetSelection(int minX, int minZ, int maxX, int maxZ)
            {
                SelMinX = Math.Min(minX, maxX); SelMaxX = Math.Max(minX, maxX);
                SelMinZ = Math.Min(minZ, maxZ); SelMaxZ = Math.Max(minZ, maxZ);
                HasSelection = true;
                _camX = (SelMinX + SelMaxX + 1) * 0.5f;
                _camZ = (SelMinZ + SelMaxZ + 1) * 0.5f;
                Invalidate();
            }

            private void StartBackgroundLoader()
            {
                _loaderCts = new CancellationTokenSource();
                var ct = _loaderCts.Token;
                string regDir = _regionDir;
                var all = _existingChunks.ToList();

                Task.Run(() =>
                {
                    long lastRedraw = Environment.TickCount64;
                    while (!ct.IsCancellationRequested)
                    {
                        // Prioritize chunks closest to current viewport center!
                        float cxNow = _camX, czNow = _camZ;
                        float halfW = (Math.Max(200, Width) / Math.Max(2f, _pxPerChunk)) * 0.65f + 2f;
                        float halfH = (Math.Max(200, Height) / Math.Max(2f, _pxPerChunk)) * 0.65f + 2f;

                        var batch = all
                            .Where(c => !_queued.ContainsKey(c) &&
                                        Math.Abs(c.cx + 0.5f - cxNow) <= halfW &&
                                        Math.Abs(c.cz + 0.5f - czNow) <= halfH)
                            .OrderBy(c => (c.cx - cxNow) * (c.cx - cxNow) + (c.cz - czNow) * (c.cz - czNow))
                            .Take(24)
                            .ToList();

                        if (batch.Count == 0)
                        {
                            Thread.Sleep(90);
                            continue;
                        }

                        foreach (var c in batch)
                        {
                            if (ct.IsCancellationRequested) return;
                            if (!_queued.TryAdd(c, 1)) continue;
                            byte[] bgra = AnvilWorldReader.RenderChunkPreviewTile(regDir, c.cx, c.cz, out short[] surfH);
                            if (bgra != null)
                            {
                                var bmp = new Bitmap(16, 16, PixelFormat.Format32bppArgb);
                                var bd = bmp.LockBits(new Rectangle(0, 0, 16, 16), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                                Marshal.Copy(bgra, 0, bd.Scan0, bgra.Length);
                                bmp.UnlockBits(bd);
                                _tileCache[c] = bmp;
                                if (surfH != null) _heightCache[c] = surfH;
                            }
                            if (Environment.TickCount64 - lastRedraw >= 70)
                            {
                                lastRedraw = Environment.TickCount64;
                                try { BeginInvoke(new Action(Invalidate)); } catch { return; }
                            }
                        }
                        try { BeginInvoke(new Action(Invalidate)); } catch { return; }
                    }
                }, ct);
            }

            private (float cx, float cz) ScreenToChunk(Point pt)
            {
                float cx = _camX + (pt.X - Width * 0.5f) / _pxPerChunk;
                float cz = _camZ + (pt.Y - Height * 0.5f) / _pxPerChunk;
                return (cx, cz);
            }

            private PointF ChunkToScreen(float cx, float cz) =>
                new PointF(Width * 0.5f + (cx - _camX) * _pxPerChunk, Height * 0.5f + (cz - _camZ) * _pxPerChunk);

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                Focus();
                if (e.Button == MouseButtons.Right || e.Button == MouseButtons.Middle)
                {
                    _isPanning = true;
                    _panStartMouse = e.Location;
                    _panStartCamX = _camX;
                    _panStartCamZ = _camZ;
                    Cursor = Cursors.SizeAll;
                }
                else if (e.Button == MouseButtons.Left && _existingChunks.Count > 0)
                {
                    var (fcx, fcz) = ScreenToChunk(e.Location);
                    _selAnchorX = (int)Math.Floor(fcx);
                    _selAnchorZ = (int)Math.Floor(fcz);
                    SelMinX = SelMaxX = _selAnchorX;
                    SelMinZ = SelMaxZ = _selAnchorZ;
                    HasSelection = true;
                    _isSelecting = true;
                    SelectionChanged?.Invoke();
                    Invalidate();
                }
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                if (_isPanning)
                {
                    _camX = _panStartCamX - (e.X - _panStartMouse.X) / _pxPerChunk;
                    _camZ = _panStartCamZ - (e.Y - _panStartMouse.Y) / _pxPerChunk;
                    Invalidate();
                }
                else if (_isSelecting)
                {
                    var (fcx, fcz) = ScreenToChunk(e.Location);
                    int cx = (int)Math.Floor(fcx), cz = (int)Math.Floor(fcz);
                    SelMinX = Math.Min(_selAnchorX, cx); SelMaxX = Math.Max(_selAnchorX, cx);
                    SelMinZ = Math.Min(_selAnchorZ, cz); SelMaxZ = Math.Max(_selAnchorZ, cz);
                    SelectionChanged?.Invoke();
                    Invalidate();
                }

                UpdateHoverAt(e.Location);
            }

            protected override void OnMouseLeave(EventArgs e)
            {
                base.OnMouseLeave(e);
                if (_hasHover)
                {
                    _hasHover = false;
                    Invalidate();
                }
            }

            private int? LookupSurfaceY(int bx, int bz, int cx, int cz)
            {
                if (_heightCache.TryGetValue((cx, cz), out var hArr) && hArr != null && hArr.Length == 256)
                {
                    int lx = bx - cx * 16;
                    int lz = bz - cz * 16;
                    if ((uint)lx < 16u && (uint)lz < 16u)
                    {
                        short v = hArr[lz * 16 + lx];
                        if (v != short.MinValue) return v;
                    }
                }
                return null;
            }

            private void UpdateHoverAt(Point pt)
            {
                var (hcx, hcz) = ScreenToChunk(pt);
                int bx = (int)Math.Floor(hcx * 16f), bz = (int)Math.Floor(hcz * 16f);
                int cx = (int)Math.Floor(hcx), cz = (int)Math.Floor(hcz);
                int? by = LookupSurfaceY(bx, bz, cx, cz);
                bool changed = !_hasHover || _hoverBx != bx || _hoverBz != bz || _hoverBy != by;
                _hasHover = true;
                _hoverBx = bx; _hoverBz = bz; _hoverCx = cx; _hoverCz = cz; _hoverBy = by;
                HoverChanged?.Invoke(bx, by, bz, cx, cz, (int)Math.Round(_pxPerChunk / 16f * 100f), _tileCache.Count, _existingChunks.Count);
                if (changed) Invalidate();
            }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                if (e.Button == MouseButtons.Right || e.Button == MouseButtons.Middle)
                {
                    _isPanning = false;
                    Cursor = Cursors.Cross;
                }
                else if (e.Button == MouseButtons.Left)
                {
                    _isSelecting = false;
                }
            }

            protected override void OnMouseWheel(MouseEventArgs e)
            {
                base.OnMouseWheel(e);
                var (beforeX, beforeZ) = ScreenToChunk(e.Location);
                float factor = e.Delta > 0 ? 1.22f : (1f / 1.22f);
                _pxPerChunk = Math.Max(3.5f, Math.Min(96f, _pxPerChunk * factor));
                // Keep chunk under cursor anchored while zooming!
                _camX = beforeX - (e.X - Width * 0.5f) / _pxPerChunk;
                _camZ = beforeZ - (e.Y - Height * 0.5f) / _pxPerChunk;
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.Clear(BackColor);

                if (_existingChunks.Count == 0)
                {
                    using (var f = new Font("Segoe UI", 11f))
                    using (var br = new SolidBrush(FgMuted))
                    {
                        string msg = "Select a Minecraft world on the left to preview & pick chunks.";
                        var sz = g.MeasureString(msg, f);
                        g.DrawString(msg, f, br, (Width - sz.Width) * 0.5f, (Height - sz.Height) * 0.5f);
                    }
                    return;
                }

                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;

                int minCx = (int)Math.Floor(_camX - Width * 0.5f / _pxPerChunk) - 1;
                int maxCx = (int)Math.Ceiling(_camX + Width * 0.5f / _pxPerChunk) + 1;
                int minCz = (int)Math.Floor(_camZ - Height * 0.5f / _pxPerChunk) - 1;
                int maxCz = (int)Math.Ceiling(_camZ + Height * 0.5f / _pxPerChunk) + 1;

                using (var placeholder = new SolidBrush(Color.FromArgb(24, 30, 46)))
                {
                    for (int cz = minCz; cz <= maxCz; cz++)
                        for (int cx = minCx; cx <= maxCx; cx++)
                        {
                            if (!_existingChunks.Contains((cx, cz))) continue;
                            var pt = ChunkToScreen(cx, cz);
                            var dst = new RectangleF(pt.X, pt.Y, _pxPerChunk + 0.35f, _pxPerChunk + 0.35f);
                            if (_tileCache.TryGetValue((cx, cz), out var bmp))
                                g.DrawImage(bmp, dst);
                            else
                                g.FillRectangle(placeholder, dst);
                        }
                }

                // Subtle chunk gridlines when zoomed in
                g.PixelOffsetMode = PixelOffsetMode.Default;
                if (_pxPerChunk >= 14f)
                {
                    using (var pGrid = new Pen(Color.FromArgb(42, 255, 255, 255), 1f))
                    {
                        for (int cx = minCx; cx <= maxCx; cx++)
                        {
                            float sx = ChunkToScreen(cx, 0).X;
                            g.DrawLine(pGrid, sx, 0, sx, Height);
                        }
                        for (int cz = minCz; cz <= maxCz; cz++)
                        {
                            float sy = ChunkToScreen(0, cz).Y;
                            g.DrawLine(pGrid, 0, sy, Width, sy);
                        }
                    }
                }

                // World spawn marker
                var spPt = ChunkToScreen(_spawnX / 16f, _spawnZ / 16f);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                PointF[] diamond = {
                    new PointF(spPt.X, spPt.Y - 7),
                    new PointF(spPt.X + 7, spPt.Y),
                    new PointF(spPt.X, spPt.Y + 7),
                    new PointF(spPt.X - 7, spPt.Y)
                };
                using (var sb = new SolidBrush(Gold)) g.FillPolygon(sb, diamond);
                using (var sp = new Pen(Color.Black, 1.5f)) g.DrawPolygon(sp, diamond);

                // Selection rectangle overlay
                if (HasSelection)
                {
                    var p0 = ChunkToScreen(SelMinX, SelMinZ);
                    var p1 = ChunkToScreen(SelMaxX + 1, SelMaxZ + 1);
                    var selR = new RectangleF(p0.X, p0.Y, p1.X - p0.X, p1.Y - p0.Y);
                    int bw = (SelMaxX - SelMinX + 1) * 16;
                    int bd = (SelMaxZ - SelMinZ + 1) * 16;
                    Color accent = (bw > 512 || bd > 512) ? Redstone : (bw > 240 || bd > 240 ? Gold : Emerald);

                    using (var fill = new SolidBrush(Color.FromArgb(62, accent))) g.FillRectangle(fill, selR);
                    using (var pen = new Pen(accent, 2.2f)) g.DrawRectangle(pen, selR.X, selR.Y, selR.Width, selR.Height);

                    string badge = $"{SelMaxX - SelMinX + 1}x{SelMaxZ - SelMinZ + 1} chunks ({bw}x{bd} blocks)";
                    using (var f = new Font("Segoe UI", 8.8f, FontStyle.Bold))
                    {
                        var sz = g.MeasureString(badge, f);
                        var br = new RectangleF(selR.X, Math.Max(4, selR.Y - sz.Height - 6), sz.Width + 12, sz.Height + 4);
                        using (var bb = new SolidBrush(Color.FromArgb(220, 16, 22, 34))) g.FillRectangle(bb, br);
                        using (var bp = new Pen(accent, 1.2f)) g.DrawRectangle(bp, br.X, br.Y, br.Width, br.Height);
                        using (var tb = new SolidBrush(accent)) g.DrawString(badge, f, tb, br.X + 6, br.Y + 2);
                    }
                }

                // Hovered block highlight + top-right live X / Y / Z HUD overlay
                if (_hasHover)
                {
                    if (!_hoverBy.HasValue) _hoverBy = LookupSurfaceY(_hoverBx, _hoverBz, _hoverCx, _hoverCz);
                    if (_pxPerChunk >= 28f)
                    {
                        var hp0 = ChunkToScreen(_hoverBx / 16f, _hoverBz / 16f);
                        float bpx = _pxPerChunk / 16f;
                        using (var hp = new Pen(Color.FromArgb(190, 255, 255, 255), 1f))
                            g.DrawRectangle(hp, hp0.X, hp0.Y, Math.Max(2f, bpx), Math.Max(2f, bpx));
                    }
                    string yText = _hoverBy.HasValue ? _hoverBy.Value.ToString() : "--";
                    string hud = $"X: {_hoverBx}   Y: {yText}   Z: {_hoverBz}   •   Chunk ({_hoverCx}, {_hoverCz})";
                    using (var f = new Font("Consolas", 9.2f, FontStyle.Bold))
                    {
                        var sz = g.MeasureString(hud, f);
                        var hr = new RectangleF(Math.Max(8, Width - sz.Width - 22), 8, sz.Width + 14, sz.Height + 6);
                        using (var hb = new SolidBrush(Color.FromArgb(228, 16, 22, 34))) g.FillRectangle(hb, hr);
                        using (var hp = new Pen(Diamond, 1.2f)) g.DrawRectangle(hp, hr.X, hr.Y, hr.Width, hr.Height);
                        using (var tb = new SolidBrush(FgLight)) g.DrawString(hud, f, tb, hr.X + 7, hr.Y + 3);
                    }
                }

                using (var border = new Pen(BgCardBorder, 1))
                    g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
            }
        }
    }
}
