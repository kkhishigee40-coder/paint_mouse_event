using System.Drawing.Imaging;
using System.Drawing.Printing;
using System.Windows.Forms;

namespace paint_mouse_event
{
    public partial class Form1 : Form
    {
        enum Mode { Free, Line, Rect }

        Bitmap bmp;                          // зураг хадгалах цаас
        Graphics g;                          // bmp дээр зурна
        Pen p = new Pen(Color.Black, 2);     // үзэг
        bool draw = false;
        int x, y;                            // эхлэх цэг
        int curX, curY;                      // одоогийн цэг
        Mode mode = Mode.Free;

        // Сонголт (баруун товчоор чирнэ эсвэл Select All)
        Rectangle selRect = Rectangle.Empty;
        bool selecting = false;
        Point selStart;

        // Undo / Redo
        List<Bitmap> undoList = new List<Bitmap>();
        List<Bitmap> redoList = new List<Bitmap>();
        const int MaxUndo = 20;

        // Файл, хэвлэх
        string? currentFile = null;
        PrintDocument printDoc = new PrintDocument();

        // Зурах талбарын дээд зах (toolbar-ын доор)
        int CanvasTop { get { return toolStrip1.Bottom; } }

        public Form1()
        {
            InitializeComponent();
            this.DoubleBuffered = true;

            Rectangle screen = Screen.PrimaryScreen!.Bounds;
            bmp = new Bitmap(screen.Width, screen.Height);
            g = Graphics.FromImage(bmp);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(this.BackColor);

            numericUpDown1.Minimum = 1;
            numericUpDown1.Maximum = 50;
            numericUpDown1.Value = 2;
            p.Width = 2;

            // Үйл явдлууд (давхардуулахгүй)
            this.Paint -= Form1_Paint;
            this.Paint += Form1_Paint;
            this.MouseDown -= Form1_MouseDown;
            this.MouseDown += Form1_MouseDown;
            this.MouseMove -= Form1_MouseMove;
            this.MouseMove += Form1_MouseMove;
            this.MouseUp -= Form1_MouseUp;
            this.MouseUp += Form1_MouseUp;
            numericUpDown1.ValueChanged -= numericUpDown1_ValueChanged;
            numericUpDown1.ValueChanged += numericUpDown1_ValueChanged;
            button1.Click -= button1_Click;
            button1.Click += button1_Click;

            printDoc.PrintPage += PrintDoc_PrintPage;

            // Tools цэсэнд "free" байхгүй бол нэмнэ
            ToolStripMenuItem? tools = FindItem(menuStrip1.Items, "tools");
            if (tools != null && FindItem(menuStrip1.Items, "free") == null)
                tools.DropDownItems.Add("free");

            // ---- File ----
            Hook("New", NewFile);
            Hook("Open", OpenFile);
            Hook("Save", SaveFile);
            Hook("Save As", SaveFileAs);
            Hook("Print", PrintFile);
            Hook("Print Preview", PrintPreview);
            Hook("Exit", () => Close());

            // ---- Edit ----
            Hook("Undo", Undo);
            Hook("Redo", Redo);
            Hook("Cut", CutSel);
            Hook("Copy", CopySel);
            Hook("Paste", PasteSel);
            Hook("Select All", SelectAll);

            // ---- Tools ----
            Hook("line", () => mode = Mode.Line);
            Hook("rectangle", () => mode = Mode.Rect);
            Hook("free", () => mode = Mode.Free);
            HookColor();

            // ---- Help ----
            Hook("Contents", () => MessageBox.Show(
                "Зөвлөмж:\n\n" +
                "• Зүүн товчоор чирж зурна.\n" +
                "• Tools → line / rectangle / free: зурах хэлбэр.\n" +
                "• Tools → Color: өнгө сонгоно.\n" +
                "• Баруун товчоор чирж хэсгийг сонгоно (Cut/Copy-д).\n" +
                "• Edit → Paste: хуулсан зургийг буулгана.",
                "Contents"));
            Hook("Index", () => MessageBox.Show(
                "File: New, Open, Save, Save As, Print, Print Preview, Exit\n" +
                "Edit: Undo, Redo, Cut, Copy, Paste, Select All\n" +
                "Tools: line, rectangle, free, Color",
                "Index"));
            Hook("Search", () => MessageBox.Show(
                "Хайлт энэ програмд дэмжигдээгүй.", "Search"));
            Hook("About...", ShowAbout);

            // ---- Toolbar ----
            HookTool("New", NewFile);
            HookTool("Open", OpenFile);
            HookTool("Save", SaveFile);
            HookTool("Print", PrintFile);
            HookTool("Cut", CutSel);
            HookTool("Copy", CopySel);
            HookTool("Paste", PasteSel);
            HookTool("Help", ShowAbout);
        }

        // ================= Цэс холбох туслахууд =================
        static string Clean(string s)
        {
            return s.Replace("&", "").Trim().ToLower();
        }

        ToolStripMenuItem? FindItem(ToolStripItemCollection items, string text)
        {
            text = text.ToLower();
            foreach (ToolStripItem it in items)
            {
                if (it is ToolStripMenuItem mi)
                {
                    if (Clean(mi.Text) == text) return mi;
                    ToolStripMenuItem? found = FindItem(mi.DropDownItems, text);
                    if (found != null) return found;
                }
            }
            return null;
        }

        void Hook(string text, Action action)
        {
            ToolStripMenuItem? item = FindItem(menuStrip1.Items, text);
            if (item != null)
                item.Click += (s, e) => action();
        }

        void HookColor()
        {
            ToolStripMenuItem? item = FindItem(menuStrip1.Items, "Color");
            if (item != null)
            {
                item.Click -= colorToolStripMenuItem1_Click;   // давхар ажиллахаас сэргийлнэ
                item.Click += (s, e) => ChooseColor();
            }
        }

        void HookTool(string text, Action action)
        {
            foreach (ToolStripItem it in toolStrip1.Items)
            {
                if (it is ToolStripButton b && Clean(b.Text) == text.ToLower())
                    b.Click += (s, e) => action();
            }
        }

        // ================= Undo / Redo =================
        void SaveState()
        {
            undoList.Add((Bitmap)bmp.Clone());
            if (undoList.Count > MaxUndo)
            {
                undoList[0].Dispose();
                undoList.RemoveAt(0);
            }
            foreach (Bitmap b in redoList) b.Dispose();
            redoList.Clear();
        }

        void ReplaceBitmap(Bitmap newBmp)
        {
            g.Dispose();
            bmp = newBmp;
            g = Graphics.FromImage(bmp);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            Invalidate();
        }

        void Undo()
        {
            if (undoList.Count == 0) return;
            redoList.Add((Bitmap)bmp.Clone());
            Bitmap prev = undoList[undoList.Count - 1];
            undoList.RemoveAt(undoList.Count - 1);
            ReplaceBitmap(prev);
        }

        void Redo()
        {
            if (redoList.Count == 0) return;
            undoList.Add((Bitmap)bmp.Clone());
            Bitmap next = redoList[redoList.Count - 1];
            redoList.RemoveAt(redoList.Count - 1);
            ReplaceBitmap(next);
        }

        // ================= File =================
        void NewFile()
        {
            SaveState();
            g.Clear(this.BackColor);
            selRect = Rectangle.Empty;
            currentFile = null;
            this.Text = "Form1";
            Invalidate();
        }

        // Зурах талбарын зургийг (toolbar-ын доорх хэсэг) буцаана
        Bitmap GetCanvasImage()
        {
            int w = Math.Max(1, ClientSize.Width);
            int h = Math.Max(1, ClientSize.Height - CanvasTop);
            Bitmap img = new Bitmap(w, h);
            using (Graphics gi = Graphics.FromImage(img))
            {
                gi.DrawImage(bmp, new Rectangle(0, 0, w, h),
                             new Rectangle(0, CanvasTop, w, h), GraphicsUnit.Pixel);
            }
            return img;
        }

        void OpenFile()
        {
            using (OpenFileDialog dlg = new OpenFileDialog())
            {
                dlg.Filter = "Зураг|*.png;*.jpg;*.jpeg;*.bmp|Бүх файл|*.*";
                if (dlg.ShowDialog() != DialogResult.OK) return;
                try
                {
                    using (Image img = Image.FromFile(dlg.FileName))
                    {
                        SaveState();
                        g.Clear(this.BackColor);
                        g.DrawImage(img, 0, CanvasTop, img.Width, img.Height);
                    }
                    currentFile = dlg.FileName;
                    this.Text = "Form1 - " + Path.GetFileName(currentFile);
                    Invalidate();
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Файл нээж чадсангүй: " + ex.Message);
                }
            }
        }

        void SaveFile()
        {
            if (currentFile == null) { SaveFileAs(); return; }
            WriteImage(currentFile);
        }

        void SaveFileAs()
        {
            using (SaveFileDialog dlg = new SaveFileDialog())
            {
                dlg.Filter = "PNG|*.png|JPEG|*.jpg|Bitmap|*.bmp";
                dlg.FileName = "zurag";
                if (dlg.ShowDialog() != DialogResult.OK) return;
                WriteImage(dlg.FileName);
            }
        }

        void WriteImage(string path)
        {
            try
            {
                ImageFormat fmt = ImageFormat.Png;
                string ext = Path.GetExtension(path).ToLower();
                if (ext == ".jpg" || ext == ".jpeg") fmt = ImageFormat.Jpeg;
                else if (ext == ".bmp") fmt = ImageFormat.Bmp;

                using (Bitmap img = GetCanvasImage())
                {
                    img.Save(path, fmt);
                }
                currentFile = path;
                this.Text = "Form1 - " + Path.GetFileName(path);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Хадгалж чадсангүй: " + ex.Message);
            }
        }

        // ================= Print =================
        void PrintDoc_PrintPage(object sender, PrintPageEventArgs e)
        {
            using (Bitmap img = GetCanvasImage())
            {
                Rectangle mb = e.MarginBounds;
                float scale = Math.Min((float)mb.Width / img.Width,
                                       (float)mb.Height / img.Height);
                int w = (int)(img.Width * scale);
                int h = (int)(img.Height * scale);
                e.Graphics!.DrawImage(img, mb.Left, mb.Top, w, h);
            }
            e.HasMorePages = false;
        }

        void PrintFile()
        {
            using (PrintDialog dlg = new PrintDialog())
            {
                dlg.Document = printDoc;
                if (dlg.ShowDialog() == DialogResult.OK)
                    printDoc.Print();
            }
        }

        void PrintPreview()
        {
            using (PrintPreviewDialog dlg = new PrintPreviewDialog())
            {
                dlg.Document = printDoc;
                dlg.Width = 900;
                dlg.Height = 700;
                dlg.ShowDialog();
            }
        }

        // ================= Edit: Cut / Copy / Paste / Select All =================
        Rectangle GetSelectionArea()
        {
            Rectangle canvas = new Rectangle(0, CanvasTop, ClientSize.Width,
                                             Math.Max(1, ClientSize.Height - CanvasTop));
            if (selRect.Width < 2 || selRect.Height < 2) return canvas;
            Rectangle r = Rectangle.Intersect(selRect, canvas);
            return (r.Width < 1 || r.Height < 1) ? canvas : r;
        }

        void SelectAll()
        {
            selRect = new Rectangle(0, CanvasTop, ClientSize.Width,
                                    Math.Max(1, ClientSize.Height - CanvasTop));
            Invalidate();
        }

        void CopySel()
        {
            Rectangle r = GetSelectionArea();
            using (Bitmap part = new Bitmap(r.Width, r.Height))
            {
                using (Graphics gp = Graphics.FromImage(part))
                {
                    gp.DrawImage(bmp, new Rectangle(0, 0, r.Width, r.Height), r, GraphicsUnit.Pixel);
                }
                Clipboard.SetImage(part);
            }
        }

        void CutSel()
        {
            CopySel();
            Rectangle r = GetSelectionArea();
            SaveState();
            using (SolidBrush br = new SolidBrush(this.BackColor))
            {
                g.FillRectangle(br, r);
            }
            selRect = Rectangle.Empty;
            Invalidate();
        }

        void PasteSel()
        {
            if (!Clipboard.ContainsImage())
            {
                MessageBox.Show("Clipboard-д зураг алга.");
                return;
            }
            Image? img = Clipboard.GetImage();
            if (img == null) return;

            Point pt = (selRect.Width >= 2 && selRect.Height >= 2)
                ? selRect.Location
                : new Point(10, CanvasTop + 10);

            SaveState();
            g.DrawImage(img, pt.X, pt.Y, img.Width, img.Height);
            selRect = new Rectangle(pt, img.Size);
            img.Dispose();
            Invalidate();
        }

        // ================= Help =================
        void ShowAbout()
        {
            MessageBox.Show("Paint програм\nХулганаар зураг зурах жишээ.", "About");
        }

        // ================= Өнгө =================
        void ChooseColor()
        {
            if (colorDialog1.ShowDialog() == DialogResult.OK)
                p.Color = colorDialog1.Color;
        }

        Rectangle GetRect(int x1, int y1, int x2, int y2)
        {
            return new Rectangle(Math.Min(x1, x2), Math.Min(y1, y2),
                                 Math.Abs(x2 - x1), Math.Abs(y2 - y1));
        }

        // ---- Designer-ээс лавлагдаж болзошгүй функцүүд ----
        private void toolStrip1_ItemClicked(object sender, ToolStripItemClickedEventArgs e) { }
        private void Form1_Load(object sender, EventArgs e) { }
        private void colorToolStripMenuItem1_Click(object sender, EventArgs e) { ChooseColor(); }

        // ================= Зурах =================
        private void Form1_Paint(object? sender, PaintEventArgs e)
        {
            e.Graphics.DrawImage(bmp, 0, 0);

            if (draw && mode == Mode.Line)
                e.Graphics.DrawLine(p, x, y, curX, curY);
            else if (draw && mode == Mode.Rect)
                e.Graphics.DrawRectangle(p, GetRect(x, y, curX, curY));

            // Сонголтын хүрээ
            if (selRect.Width > 1 && selRect.Height > 1)
            {
                using (Pen sp = new Pen(Color.Blue, 1))
                {
                    sp.DashStyle = System.Drawing.Drawing2D.DashStyle.Dash;
                    e.Graphics.DrawRectangle(sp, selRect);
                }
            }
        }

        private void Form1_MouseDown(object? sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right)
            {
                selecting = true;
                selStart = e.Location;
                selRect = Rectangle.Empty;
                return;
            }

            selRect = Rectangle.Empty;
            SaveState();
            draw = true;
            x = e.X;
            y = e.Y;
            curX = e.X;
            curY = e.Y;
        }

        private void Form1_MouseMove(object? sender, MouseEventArgs e)
        {
            if (selecting)
            {
                selRect = GetRect(selStart.X, selStart.Y, e.X, e.Y);
                Invalidate();
                return;
            }

            if (!draw) return;

            if (mode == Mode.Free)
            {
                g.DrawLine(p, x, y, e.X, e.Y);
                x = e.X;
                y = e.Y;
            }
            curX = e.X;
            curY = e.Y;
            Invalidate();
        }

        private void Form1_MouseUp(object? sender, MouseEventArgs e)
        {
            if (selecting)
            {
                selecting = false;
                Invalidate();
                return;
            }

            if (!draw) return;

            if (mode == Mode.Line)
                g.DrawLine(p, x, y, e.X, e.Y);
            else if (mode == Mode.Rect)
                g.DrawRectangle(p, GetRect(x, y, e.X, e.Y));

            draw = false;
            Invalidate();
        }

        private void numericUpDown1_ValueChanged(object? sender, EventArgs e)
        {
            p.Width = (float)numericUpDown1.Value;
        }

        private void button1_Click(object? sender, EventArgs e)
        {
            Close();
        }
    }
}