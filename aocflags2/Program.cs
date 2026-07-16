using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace aocflags2
{
    public class PixelArtPictureBox : PictureBox
    {
        protected override void OnPaint(PaintEventArgs paintEventArgs)
        {
            paintEventArgs.Graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
            paintEventArgs.Graphics.PixelOffsetMode = PixelOffsetMode.Half;
            paintEventArgs.Graphics.SmoothingMode = SmoothingMode.None;
            base.OnPaint(paintEventArgs);
        }
    }

    public class MainForm : Form
    {
        private const int FlagWidth = 36;
        private const int FlagHeight = 24;
        private const int FlagsPerColumn = 10;

        private string targetFolder = "";
        private string txtPath = "";
        private string pngPath = "";

        private List<FlagItem> allFlags = new List<FlagItem>();
        private Bitmap masterFlagsImage = null;

        private System.Windows.Forms.Timer filePollTimer;
        private DateTime lastKnownPngWriteTime;
        private DateTime lastKnownTxtWriteTime;
        private bool isCurrentlySaving = false;

        // UI Elements - Cleaned up background PictureBox to use native Form Background
        private Button btnSelectFolder;
        private Button btnUploadReplacement;
        private TextBox txtSearch;
        private CheckBox chkHideNameless;
        private CheckBox chkOnlyMonocolor;
        private ListBox listFlags;
        private PixelArtPictureBox picCurrentFlag;
        private Label lblStatus;
        private Label lblStats;
        private Label lblNameStats;

        private class FlagItem
        {
            public int OriginalIndex { get; set; }
            public string CleanName { get; set; }
            public bool IsValidName { get; set; }
            public bool IsMonocolor { get; set; }
            public override string ToString() => IsValidName ? CleanName : $"[Index {OriginalIndex}] Unnamed";
        }

        [STAThread]
        static void Main()
        {
            Application.ThreadException += (sender, args) =>
            {
                MessageBox.Show($"UI Exception:\n{args.Exception.Message}\n\nStack:\n{args.Exception.StackTrace}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            };

            AppDomain.CurrentDomain.UnhandledException += (sender, args) =>
            {
                Exception ex = args.ExceptionObject as Exception;
                MessageBox.Show($"Core Exception:\n{ex?.Message}\n\nStack:\n{ex?.StackTrace}", "Fatal Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            };

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            try
            {
                Application.Run(new MainForm());
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Startup Crash:\n{ex.Message}\n\nStack Trace:\n{ex.StackTrace}",
                                "Fatal Startup Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        public MainForm()
        {
            Text = "Ages of Conflict Flag Image Editor";
            Width = 520;
            Height = 540;
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;

            try
            {
                this.BackgroundImage = aocflags2.Properties.Resources.background;
                this.BackgroundImageLayout = ImageLayout.Stretch;
                this.DoubleBuffered = true;
            }
            catch
            {
                this.BackColor = SystemColors.Control;
            }

            try
            {
                this.Icon = aocflags2.Properties.Resources.icon;
            }
            catch
            {
                this.Icon = null;
            }

            InitializeUI();
            InitializeTimer();
        }

        private void InitializeUI()
        {
            btnSelectFolder = new Button { Text = "1. Select Folder", Left = 20, Top = 20, Width = 130 };
            btnSelectFolder.Click += BtnSelectFolder_Click;

            btnUploadReplacement = new Button { Text = "2. Replace Flag Image", Left = 160, Top = 20, Width = 150, Enabled = false };
            btnUploadReplacement.Click += BtnUploadReplacement_Click;

            Label lblSearch = new Label { Text = "Search:", Left = 20, Top = 62, Width = 50 };
            txtSearch = new TextBox { Left = 75, Top = 60, Width = 195, Enabled = false };
            txtSearch.TextChanged += FilterChanged;

            chkHideNameless = new CheckBox { Text = "Hide Nameless Entries", Left = 20, Top = 90, Width = 160, Enabled = false };
            chkHideNameless.CheckedChanged += FilterChanged;

            chkOnlyMonocolor = new CheckBox { Text = "Show Only Monocolor Flags", Left = 185, Top = 90, Width = 180, Enabled = false };
            chkOnlyMonocolor.CheckedChanged += FilterChanged;

            listFlags = new ListBox { Left = 20, Top = 120, Width = 250, Height = 230 };
            listFlags.SelectedIndexChanged += ListFlags_SelectedIndexChanged;

            picCurrentFlag = new PixelArtPictureBox
            {
                Left = 290,
                Top = 120,
                Width = 180,
                Height = 120,
                BorderStyle = BorderStyle.FixedSingle,
                SizeMode = PictureBoxSizeMode.Zoom
            };

            Font labelFont;
            try
            {
                labelFont = new Font(this.Font.FontFamily, 9, FontStyle.Bold);
            }
            catch
            {
                labelFont = new Font(FontFamily.GenericSansSerif, 9, FontStyle.Bold);
            }

            lblStats = new Label { Text = "Multi-color Flags: -- / -- (--%)", Left = 20, Top = 365, Width = 440, Height = 20, Font = labelFont };
            lblNameStats = new Label { Text = "Named Countries: -- / -- (--%)", Left = 20, Top = 385, Width = 440, Height = 20, Font = labelFont };
            lblStatus = new Label { Text = "Please direct the app to your folder.", Left = 20, Top = 450, Width = 460, Height = 25 };

            Control[] uiControls =
            {
                btnSelectFolder,
                btnUploadReplacement,
                lblSearch,
                txtSearch,
                chkHideNameless,
                chkOnlyMonocolor,
                listFlags,
                picCurrentFlag,
                lblStats,
                lblNameStats,
                lblStatus
            };

            foreach (Control c in uiControls)
            {
                Controls.Add(c);

                if (c is Label || c is CheckBox)
                {
                    c.BackColor = Color.Transparent;
                }
            }
        }

        private void InitializeTimer()
        {
            filePollTimer = new System.Windows.Forms.Timer();
            filePollTimer.Interval = 700;
            filePollTimer.Tick += FilePollTimer_Tick;
        }

        private void FilePollTimer_Tick(object sender, EventArgs e)
        {
            if (string.IsNullOrEmpty(targetFolder) || isCurrentlySaving) return;

            if (File.Exists(pngPath) && File.Exists(txtPath))
            {
                DateTime currentPngTime = File.GetLastWriteTime(pngPath);
                DateTime currentTxtTime = File.GetLastWriteTime(txtPath);

                if (currentPngTime != lastKnownPngWriteTime || currentTxtTime != lastKnownTxtWriteTime)
                {
                    lastKnownPngWriteTime = currentPngTime;
                    lastKnownTxtWriteTime = currentTxtTime;
                    LoadFiles();
                }
            }
        }

        private void BtnSelectFolder_Click(object sender, EventArgs e)
        {
            using (var fbd = new FolderBrowserDialog())
            {
                if (fbd.ShowDialog() == DialogResult.OK)
                {
                    targetFolder = fbd.SelectedPath;
                    txtPath = Path.Combine(targetFolder, "flagNames.txt");
                    pngPath = Path.Combine(targetFolder, "flags.png");

                    if (!File.Exists(txtPath) || !File.Exists(pngPath))
                    {
                        MessageBox.Show("Could not find flagNames.txt and flags.png in that folder.", "Files Missing", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        return;
                    }

                    lastKnownPngWriteTime = File.GetLastWriteTime(pngPath);
                    lastKnownTxtWriteTime = File.GetLastWriteTime(txtPath);

                    LoadFiles();
                    filePollTimer.Start();
                }
            }
        }

        private void LoadFiles()
        {
            try
            {
                var lines = File.ReadAllLines(txtPath);
                allFlags.Clear();

                int structuralIndex = 0;
                int namedEntriesCount = 0;

                foreach (var line in lines)
                {
                    if (string.IsNullOrWhiteSpace(line) || line.StartsWith("NOTE:") || line.StartsWith("This file"))
                        continue;

                    string cleaned = line.Trim();
                    cleaned = Regex.Replace(cleaned, @"^\d+\.\s*", "");

                    bool isJustNumber = int.TryParse(cleaned, out _) || string.IsNullOrWhiteSpace(cleaned);

                    FlagItem item = new FlagItem
                    {
                        OriginalIndex = structuralIndex,
                        CleanName = isJustNumber ? "" : cleaned,
                        IsValidName = !isJustNumber
                    };

                    if (item.IsValidName) namedEntriesCount++;

                    allFlags.Add(item);
                    structuralIndex++;
                }

                if (masterFlagsImage != null) masterFlagsImage.Dispose();
                using (var stream = new FileStream(pngPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    using (var tempBmp = new Bitmap(stream)) { masterFlagsImage = new Bitmap(tempBmp); }
                }

                txtSearch.Enabled = true;
                chkHideNameless.Enabled = true;
                chkOnlyMonocolor.Enabled = true;
                btnUploadReplacement.Enabled = true;

                AnalyzeFlagsAndCalculateStatistics();
                ApplyFilter();

                double namePercent = allFlags.Count > 0 ? ((double)namedEntriesCount / allFlags.Count) * 100 : 0;
                lblNameStats.Text = $"Named Entries: {namedEntriesCount} / {allFlags.Count} ({namePercent:F1}%)";
                lblStatus.Text = "Files loaded successfully!";
            }
            catch (Exception ex)
            {
                lblStatus.Text = $"Sync Error: {ex.Message}";
            }
        }

        private void AnalyzeFlagsAndCalculateStatistics()
        {
            if (masterFlagsImage == null || allFlags.Count == 0) return;

            int multiColorCount = 0;
            int totalCount = allFlags.Count;

            for (int i = 0; i < totalCount; i++)
            {
                Rectangle rect = GetFlagRectangle(i);
                if (rect.Right > masterFlagsImage.Width || rect.Bottom > masterFlagsImage.Height) continue;

                HashSet<int> uniqueColors = new HashSet<int>();
                for (int y = rect.Top; y < rect.Bottom; y++)
                {
                    for (int x = rect.Left; x < rect.Right; x++)
                    {
                        Color pixel = masterFlagsImage.GetPixel(x, y);
                        if (pixel.A == 0) continue;
                        uniqueColors.Add(pixel.ToArgb());
                    }
                }

                bool isMonocolor = uniqueColors.Count <= 1;
                allFlags[i].IsMonocolor = isMonocolor;

                if (!isMonocolor) multiColorCount++;
            }

            double percentage = totalCount > 0 ? ((double)multiColorCount / totalCount) * 100 : 0;
            lblStats.Text = $"Detailed Flags: {multiColorCount} / {totalCount} ({percentage:F1}%)";
        }

        private void FilterChanged(object sender, EventArgs e) => ApplyFilter();

        private void ApplyFilter()
        {
            listFlags.BeginUpdate();
            var selectedItem = listFlags.SelectedItem as FlagItem;
            listFlags.Items.Clear();

            string searchTerm = txtSearch.Text.Trim();

            var filtered = allFlags.AsEnumerable();

            if (!string.IsNullOrEmpty(searchTerm))
            {
                filtered = filtered.Where(f => f.CleanName.IndexOf(searchTerm, StringComparison.OrdinalIgnoreCase) >= 0);
            }

            if (chkHideNameless.Checked)
            {
                filtered = filtered.Where(f => f.IsValidName);
            }

            if (chkOnlyMonocolor.Checked)
            {
                filtered = filtered.Where(f => f.IsMonocolor);
            }

            foreach (var item in filtered)
            {
                listFlags.Items.Add(item);
            }

            if (selectedItem != null && listFlags.Items.Contains(selectedItem))
                listFlags.SelectedItem = selectedItem;
            else if (listFlags.Items.Count > 0)
                listFlags.SelectedIndex = 0;
            else if (picCurrentFlag.Image != null)
                picCurrentFlag.Image = null;

            listFlags.EndUpdate();
        }

        private void ListFlags_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (!(listFlags.SelectedItem is FlagItem selectedFlag) || masterFlagsImage == null) return;

            Rectangle srcRect = GetFlagRectangle(selectedFlag.OriginalIndex);
            Bitmap currentFlag = new Bitmap(FlagWidth, FlagHeight);

            using (Graphics g = Graphics.FromImage(currentFlag))
            {
                g.DrawImage(masterFlagsImage, new Rectangle(0, 0, FlagWidth, FlagHeight), srcRect, GraphicsUnit.Pixel);
            }

            if (picCurrentFlag.Image != null) picCurrentFlag.Image.Dispose();
            picCurrentFlag.Image = currentFlag;
        }

        private Rectangle GetFlagRectangle(int index)
        {
            int col = index / FlagsPerColumn;
            int rowInCol = index % FlagsPerColumn;
            int x = col * FlagWidth;
            int y = (FlagsPerColumn - 1 - rowInCol) * FlagHeight;
            return new Rectangle(x, y, FlagWidth, FlagHeight);
        }

        private void BtnUploadReplacement_Click(object sender, EventArgs e)
        {
            if (!(listFlags.SelectedItem is FlagItem selectedFlag)) return;

            using (var ofd = new OpenFileDialog())
            {
                ofd.Filter = "Image Files|*.png;*.jpg;*.jpeg;*.bmp";
                if (ofd.ShowDialog() == DialogResult.OK)
                {
                    using (Bitmap uploadedImg = new Bitmap(ofd.FileName))
                    {
                        Bitmap processedFlag = ResizeWithNearestNeighborBounds(uploadedImg, FlagWidth, FlagHeight);
                        Rectangle targetRect = GetFlagRectangle(selectedFlag.OriginalIndex);

                        isCurrentlySaving = true;

                        using (Graphics g = Graphics.FromImage(masterFlagsImage))
                        {
                            g.CompositingMode = CompositingMode.SourceCopy;
                            g.FillRectangle(Brushes.Transparent, targetRect);
                            g.DrawImage(processedFlag, targetRect, new Rectangle(0, 0, FlagWidth, FlagHeight), GraphicsUnit.Pixel);
                        }

                        masterFlagsImage.Save(pngPath, System.Drawing.Imaging.ImageFormat.Png);
                        lastKnownPngWriteTime = File.GetLastWriteTime(pngPath);

                        AnalyzeFlagsAndCalculateStatistics();
                        ApplyFilter();
                        ListFlags_SelectedIndexChanged(null, null);
                        lblStatus.Text = $"Saved and updated locally: {selectedFlag.CleanName}";
                        processedFlag.Dispose();

                        isCurrentlySaving = false;
                    }
                }
            }
        }

        private Bitmap ResizeWithNearestNeighborBounds(Bitmap source, int targetW, int targetH)
        {
            Bitmap canvas = new Bitmap(targetW, targetH);
            canvas.MakeTransparent();

            float ratioX = (float)targetW / source.Width;
            float ratioY = (float)targetH / source.Height;
            float scale = Math.Min(ratioX, ratioY);

            int finalWidth = (int)Math.Round(source.Width * scale);
            int finalHeight = (int)Math.Round(source.Height * scale);

            int posX = (targetW - finalWidth) / 2;
            int posY = (targetH - finalHeight) / 2;

            using (Graphics g = Graphics.FromImage(canvas))
            {
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.SmoothingMode = SmoothingMode.None;
                g.DrawImage(source, new Rectangle(posX, posY, finalWidth, finalHeight), new Rectangle(0, 0, source.Width, source.Height), GraphicsUnit.Pixel);
            }
            return canvas;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (filePollTimer != null) filePollTimer.Dispose();
                if (masterFlagsImage != null) masterFlagsImage.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}