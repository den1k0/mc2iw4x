using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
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
        private readonly CheckBox _chkCompile = new CheckBox();
        private readonly CheckBox _chkClean = new CheckBox();
        private readonly CheckBox _chkTeamZones = new CheckBox();
        private readonly CheckBox _chkMirrorX = new CheckBox();
        private readonly CheckBox _chkRedstone = new CheckBox();
        private readonly CheckBox _chkCmdBlocks = new CheckBox();

        private readonly DataGridView _gridPlacements = new DataGridView();
        private readonly TextBox _txtLog = new TextBox();
        private readonly ProgressBar _progress = new ProgressBar();
        private readonly Button _btnBuild = new Button();
        private readonly Button _btnCancel = new Button();
        private readonly Button _btnOpenOut = new Button();

        private CancellationTokenSource _cts;

        private static readonly Color BgDark = Color.FromArgb(24, 27, 34);
        private static readonly Color BgPanel = Color.FromArgb(32, 36, 46);
        private static readonly Color BgInput = Color.FromArgb(42, 47, 58);
        private static readonly Color FgLight = Color.FromArgb(232, 236, 244);
        private static readonly Color FgMuted = Color.FromArgb(160, 170, 188);
        private static readonly Color Accent = Color.FromArgb(62, 142, 235);
        private static readonly Color AccentGreen = Color.FromArgb(46, 160, 92);

        public MainForm()
        {
            Text = "mc2iw4x — Minecraft NBT to IW4x Map Porter";
            Size = new Size(1120, 740);
            MinimumSize = new Size(960, 640);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = BgDark;
            ForeColor = FgLight;
            Font = new Font("Segoe UI", 9.5f);
            AllowDrop = true;

            DragEnter += OnFilesDragEnter;
            DragDrop += OnFilesDragDrop;

            BuildUi();
            LoadDefaults();
        }

        private void BuildUi()
        {
            // Top toolbar
            var topBar = new Panel { Dock = DockStyle.Top, Height = 48, BackColor = BgPanel, Padding = new Padding(12, 8, 12, 8) };
            var lblTitle = new Label
            {
                Text = "mc2iw4x",
                Font = new Font("Segoe UI", 13f, FontStyle.Bold),
                ForeColor = Accent,
                AutoSize = true,
                Location = new Point(12, 11)
            };
            var lblSub = new Label
            {
                Text = "Minecraft Structure (.nbt / .mcfunction) -> IW4x Map Porter",
                ForeColor = FgMuted,
                AutoSize = true,
                Location = new Point(100, 15)
            };
            var btnLoadPreset = MakeButton("Load Preset...", 112, BgInput);
            btnLoadPreset.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnLoadPreset.Location = new Point(Width - 260, 9);
            btnLoadPreset.Click += (s, e) => LoadPresetDialog();

            var btnSavePreset = MakeButton("Save Preset...", 112, BgInput);
            btnSavePreset.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            btnSavePreset.Location = new Point(Width - 140, 9);
            btnSavePreset.Click += (s, e) => SavePresetDialog();

            topBar.Controls.AddRange(new Control[] { lblTitle, lblSub, btnLoadPreset, btnSavePreset });

            // Main split container (apply SplitterDistance & MinSizes in Load after initial layout!)
            var split = new SplitContainer
            {
                Dock = DockStyle.Fill,
                SplitterWidth = 6,
                BackColor = BgDark
            };

            // Left panel: configuration form
            var leftScroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(12), BackColor = BgDark };
            int y = 8;

            y = AddSectionHeader(leftScroll, "Paths & Tools", y);
            y = AddPathRow(leftScroll, "IW4x Directory:", _txtIw4xDir, y, () => BrowseFolder(_txtIw4xDir));
            y = AddPathRow(leftScroll, "Minecraft JAR:", _txtMcJar, y, () => BrowseFile(_txtMcJar, "Minecraft Client JAR (*.jar)|*.jar"));
            y = AddLabeledRow(leftScroll, "Template Zone:", _txtTemplate, y);

            y += 8;
            y = AddSectionHeader(leftScroll, "Map Metadata", y);
            y = AddLabeledRow(leftScroll, "Map ID (mp_*):", _txtMapName, y);
            y = AddLabeledRow(leftScroll, "Display Name:", _txtDisplayName, y);
            y = AddLabeledRow(leftScroll, "Description:", _txtDescription, y);

            _numScale.Minimum = 16; _numScale.Maximum = 72; _numScale.DecimalPlaces = 1; _numScale.Increment = 2; _numScale.Value = 36;
            StyleControl(_numScale);
            y = AddLabeledRow(leftScroll, "Units / Block:", _numScale, y);

            y += 8;
            y = AddSectionHeader(leftScroll, "Atmosphere & Factions", y);
            _cmbBiome.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbBiome.Items.AddRange(new object[] { "Snowy Taiga", "Plains", "Forest", "Desert", "Jungle" });
            StyleControl(_cmbBiome);
            y = AddLabeledRow(leftScroll, "Biome Tint:", _cmbBiome, y);

            _cmbWeather.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbWeather.Items.AddRange(new object[] { "Snow (Derail)", "Rain (Underpass)", "Overcast Fog", "Clear Day", "Indoor / Dungeon", "None (No FX/Fog)" });
            StyleControl(_cmbWeather);
            y = AddLabeledRow(leftScroll, "Weather / FX:", _cmbWeather, y);

            _cmbSky.DropDownStyle = ComboBoxStyle.DropDownList;
            foreach (var sp in MapBuildConfig.SkyPresets) _cmbSky.Items.Add(sp.Label);
            StyleControl(_cmbSky);
            y = AddLabeledRow(leftScroll, "Skybox:", _cmbSky, y);

            _cmbFactions.DropDownStyle = ComboBoxStyle.DropDownList;
            foreach (var fp in MapBuildConfig.FactionPresets) _cmbFactions.Items.Add(fp.Label);
            StyleControl(_cmbFactions);
            y = AddLabeledRow(leftScroll, "Factions:", _cmbFactions, y);

            y += 6;
            _chkCompile.Text = "Compile & install fastfiles via IW4x ZoneBuilder";
            _chkCompile.AutoSize = true; _chkCompile.Location = new Point(14, y); _chkCompile.ForeColor = FgLight;
            leftScroll.Controls.Add(_chkCompile); y += 26;

            _chkClean.Text = "Clean temporary build folders after compiling";
            _chkClean.AutoSize = true; _chkClean.Location = new Point(14, y); _chkClean.ForeColor = FgLight;
            leftScroll.Controls.Add(_chkClean); y += 26;

            _chkTeamZones.Text = "Enable useteamzones (loads IW4x faction fastfiles)";
            _chkTeamZones.AutoSize = true; _chkTeamZones.Location = new Point(14, y); _chkTeamZones.ForeColor = FgLight;
            leftScroll.Controls.Add(_chkTeamZones); y += 26;

            _chkMirrorX.Text = "Mirror map horizontally (X axis)";
            _chkMirrorX.AutoSize = true; _chkMirrorX.Location = new Point(14, y); _chkMirrorX.ForeColor = FgLight;
            leftScroll.Controls.Add(_chkMirrorX); y += 26;

            _chkRedstone.Text = "Enable interactive redstone (buttons, plates, doors, pistons)";
            _chkRedstone.AutoSize = true; _chkRedstone.Location = new Point(14, y); _chkRedstone.ForeColor = FgLight;
            leftScroll.Controls.Add(_chkRedstone); y += 26;

            _chkCmdBlocks.Text = "Enable command blocks (particles, sounds, /say, /setblock)";
            _chkCmdBlocks.AutoSize = true; _chkCmdBlocks.Location = new Point(14, y); _chkCmdBlocks.ForeColor = FgLight;
            leftScroll.Controls.Add(_chkCmdBlocks);

            split.Panel1.Controls.Add(leftScroll);

            // Right panel: placements grid on top, build log + actions on bottom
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
                    split.Panel1MinSize = 360;
                    split.Panel2MinSize = 420;
                    split.SplitterDistance = 420;
                    rightSplit.Panel1MinSize = 180;
                    rightSplit.Panel2MinSize = 180;
                    rightSplit.SplitterDistance = Math.Max(180, Math.Min(rightSplit.Height - 200, 285));
                }
                catch { }
            };

            // Top right: NBT placements
            var placePanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10), BackColor = BgDark };
            var placeTop = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 36, FlowDirection = FlowDirection.LeftToRight, BackColor = BgDark };
            var btnAddNbt = MakeButton("+ Add .nbt File(s)", 135, Accent);
            btnAddNbt.Click += (s, e) => AddNbtFilesDialog();
            var btnImportMcFn = MakeButton("Import .mcfunction...", 150, BgInput);
            btnImportMcFn.Click += (s, e) => ImportMcFunctionDialog();
            var btnRemove = MakeButton("Remove Selected", 125, BgInput);
            btnRemove.Click += (s, e) => RemoveSelectedPlacements();
            var btnClear = MakeButton("Clear", 68, BgInput);
            btnClear.Click += (s, e) => _gridPlacements.Rows.Clear();
            placeTop.Controls.AddRange(new Control[] { btnAddNbt, btnImportMcFn, btnRemove, btnClear });

            var lblHint = new Label
            {
                Text = "Drag & drop .nbt or .mcfunction files anywhere onto this window. Edit X / Y / Z offsets for multi-piece maps.",
                Dock = DockStyle.Top,
                Height = 22,
                ForeColor = FgMuted,
                Font = new Font("Segoe UI", 8.5f)
            };

            _gridPlacements.Dock = DockStyle.Fill;
            _gridPlacements.BackgroundColor = BgPanel;
            _gridPlacements.BorderStyle = BorderStyle.None;
            _gridPlacements.AllowUserToAddRows = false;
            _gridPlacements.RowHeadersVisible = false;
            _gridPlacements.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            _gridPlacements.EnableHeadersVisualStyles = false;
            _gridPlacements.ColumnHeadersDefaultCellStyle.BackColor = BgInput;
            _gridPlacements.ColumnHeadersDefaultCellStyle.ForeColor = FgLight;
            _gridPlacements.DefaultCellStyle.BackColor = BgPanel;
            _gridPlacements.DefaultCellStyle.ForeColor = FgLight;
            _gridPlacements.DefaultCellStyle.SelectionBackColor = Accent;
            _gridPlacements.GridColor = Color.FromArgb(48, 54, 68);
            _gridPlacements.Columns.Add(new DataGridViewTextBoxColumn { Name = "File", HeaderText = "NBT File Path", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
            _gridPlacements.Columns.Add(new DataGridViewTextBoxColumn { Name = "X", HeaderText = "Offset X", Width = 68 });
            _gridPlacements.Columns.Add(new DataGridViewTextBoxColumn { Name = "Y", HeaderText = "Offset Y", Width = 68 });
            _gridPlacements.Columns.Add(new DataGridViewTextBoxColumn { Name = "Z", HeaderText = "Offset Z", Width = 68 });

            placePanel.Controls.Add(_gridPlacements);
            placePanel.Controls.Add(lblHint);
            placePanel.Controls.Add(placeTop);
            rightSplit.Panel1.Controls.Add(placePanel);

            // Bottom right: log + build bar
            var logPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10), BackColor = BgDark };
            var lblLog = new Label { Text = "Build Output", Dock = DockStyle.Top, Height = 22, ForeColor = FgMuted, Font = new Font("Segoe UI", 9f, FontStyle.Bold) };

            _txtLog.Dock = DockStyle.Fill;
            _txtLog.Multiline = true;
            _txtLog.ReadOnly = true;
            _txtLog.ScrollBars = ScrollBars.Vertical;
            _txtLog.BackColor = Color.FromArgb(16, 19, 25);
            _txtLog.ForeColor = Color.FromArgb(204, 224, 210);
            _txtLog.BorderStyle = BorderStyle.FixedSingle;
            _txtLog.Font = new Font("Consolas", 9f);

            var bottomBar = new Panel { Dock = DockStyle.Bottom, Height = 64, Padding = new Padding(0, 8, 0, 0), BackColor = BgDark };
            _progress.Dock = DockStyle.Top;
            _progress.Height = 10;
            _progress.Minimum = 0; _progress.Maximum = 100;

            var btnFlow = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 38, FlowDirection = FlowDirection.RightToLeft, BackColor = BgDark };
            _btnBuild.Text = "Build && Install Map";
            _btnBuild.Width = 175; _btnBuild.Height = 32;
            _btnBuild.FlatStyle = FlatStyle.Flat; _btnBuild.FlatAppearance.BorderSize = 0;
            _btnBuild.BackColor = AccentGreen; _btnBuild.ForeColor = Color.White;
            _btnBuild.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            _btnBuild.Click += async (s, e) => await RunBuildAsync();

            _btnCancel.Text = "Cancel";
            _btnCancel.Width = 85; _btnCancel.Height = 32; _btnCancel.Enabled = false;
            _btnCancel.FlatStyle = FlatStyle.Flat; _btnCancel.FlatAppearance.BorderSize = 0;
            _btnCancel.BackColor = Color.FromArgb(165, 58, 58); _btnCancel.ForeColor = Color.White;
            _btnCancel.Click += (s, e) => _cts?.Cancel();

            _btnOpenOut.Text = "Open usermaps";
            _btnOpenOut.Width = 120; _btnOpenOut.Height = 32;
            _btnOpenOut.FlatStyle = FlatStyle.Flat; _btnOpenOut.FlatAppearance.BorderSize = 0;
            _btnOpenOut.BackColor = BgInput; _btnOpenOut.ForeColor = FgLight;
            _btnOpenOut.Click += (s, e) =>
            {
                string dir = Path.Combine(_txtIw4xDir.Text.Trim(), "usermaps");
                if (Directory.Exists(dir)) Process.Start(new ProcessStartInfo("explorer.exe", dir) { UseShellExecute = true });
            };

            btnFlow.Controls.AddRange(new Control[] { _btnBuild, _btnCancel, _btnOpenOut });
            bottomBar.Controls.Add(_progress);
            bottomBar.Controls.Add(btnFlow);

            logPanel.Controls.Add(_txtLog);
            logPanel.Controls.Add(lblLog);
            logPanel.Controls.Add(bottomBar);
            rightSplit.Panel2.Controls.Add(logPanel);

            split.Panel2.Controls.Add(rightSplit);
            Controls.Add(split);
            Controls.Add(topBar);
        }

        private static Button MakeButton(string text, int width, Color bg) => new Button
        {
            Text = text, Width = width, Height = 29, FlatStyle = FlatStyle.Flat,
            BackColor = bg, ForeColor = Color.White, Margin = new Padding(0, 0, 6, 0),
            FlatAppearance = { BorderSize = 0 }
        };

        private static void StyleControl(Control c) { c.BackColor = BgInput; c.ForeColor = FgLight; }

        private int AddSectionHeader(Panel p, string title, int y)
        {
            p.Controls.Add(new Label
            {
                Text = title, Location = new Point(12, y), AutoSize = true,
                Font = new Font("Segoe UI", 10f, FontStyle.Bold), ForeColor = Accent
            });
            return y + 26;
        }

        private int AddLabeledRow(Panel p, string label, Control input, int y)
        {
            p.Controls.Add(new Label { Text = label, Location = new Point(14, y + 3), Width = 115, ForeColor = FgMuted });
            input.Location = new Point(132, y);
            input.Width = 240;
            StyleControl(input);
            p.Controls.Add(input);
            return y + 30;
        }

        private int AddPathRow(Panel p, string label, TextBox txt, int y, Action onBrowse)
        {
            p.Controls.Add(new Label { Text = label, Location = new Point(14, y + 3), Width = 115, ForeColor = FgMuted });
            txt.Location = new Point(132, y);
            txt.Width = 200;
            StyleControl(txt);
            var btn = MakeButton("...", 34, BgInput);
            btn.Location = new Point(338, y - 1);
            btn.Height = 25;
            btn.Click += (s, e) => onBrowse();
            p.Controls.Add(txt);
            p.Controls.Add(btn);
            return y + 30;
        }

        private void LoadDefaults()
        {
            var cfg = new MapBuildConfig
            {
                Iw4xDir = MapBuildConfig.DetectDefaultIw4xDir(),
                MinecraftJarPath = MapBuildConfig.DetectLatestMinecraftJar()
            };
            ApplyConfigToUi(cfg);
            AppendLog("Ready. Drag & drop .nbt files or a .mcfunction script to begin.");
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
                EnableCommandBlocks = _chkCmdBlocks.Checked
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
            if (_txtMapName.Text == "mp_minecraft_map" && !string.IsNullOrWhiteSpace(stem))
            {
                string clean = stem.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
                if (clean.Length == 0) clean = stem;
                _txtMapName.Text = MapBuildConfig.SanitizeMapName(clean);
                _txtDisplayName.Text = char.ToUpperInvariant(clean[0]) + clean.Substring(1);
            }
        }

        private void AddNbtFilesDialog()
        {
            using (var dlg = new OpenFileDialog { Filter = "Minecraft Structure (*.nbt)|*.nbt", Multiselect = true })
            {
                if (dlg.ShowDialog() != DialogResult.OK) return;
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
            using (var dlg = new SaveFileDialog { Filter = "mc2iw4x Preset (*.mc2iw4x.json)|*.mc2iw4x.json", FileName = MapBuildConfig.SanitizeMapName(_txtMapName.Text) + ".mc2iw4x.json" })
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
            _txtLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {line}{Environment.NewLine}");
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
            _btnBuild.Enabled = false;
            _btnCancel.Enabled = true;
            _cts = new CancellationTokenSource();

            try
            {
                var pipeline = new MapPortPipeline();
                await Task.Run(() => pipeline.Run(cfg, AppendLog, SetProgress, _cts.Token), _cts.Token);
                MessageBox.Show($"Successfully built '{cfg.MapName}'!\n\nLaunch IW4x and run: /map {cfg.MapName}", "mc2iw4x", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (OperationCanceledException)
            {
                AppendLog("Build cancelled by user.");
            }
            catch (Exception ex)
            {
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
    }
}
