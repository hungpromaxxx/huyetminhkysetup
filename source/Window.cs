using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: AssemblyTitle("HMK Chia File")]
[assembly: AssemblyDescription("Chia, gửi cập nhật và ghép tệp ngoại tuyến")]
[assembly: AssemblyVersion("1.0.0.0")]

namespace HmkParts
{
    internal sealed class Window : Form
    {
        readonly TabControl tabs = new TabControl();
        readonly TextBox source = new TextBox(), prefix = new TextBox(), splitFolder = new TextBox();
        readonly NumericUpDown size = new NumericUpDown();
        readonly ComboBox strategy = new ComboBox(), sendMode = new ComboBox();
        readonly TextBox sendManifest = new TextBox(), sendFolder = new TextBox(), joinManifest = new TextBox();
        readonly ProgressBar meter = new ProgressBar();
        readonly Label status = new Label();
        readonly Button stop = new Button(), openResult = new Button();
        string lastFolder;
        CancellationTokenSource cancellation;
        bool closeRequested;

        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new Window());
        }

        public Window()
        {
            Text = "HMK Chia File"; Font = new Font("Segoe UI", 10);
            AutoScaleMode = AutoScaleMode.Dpi;
            Icon = Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location);
            ClientSize = new Size(706, 498); MinimumSize = new Size(590, 500);
            StartPosition = FormStartPosition.CenterScreen;
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(14) };
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(new Label { Text = "Chia và ghép tệp", AutoSize = true,
                Font = new Font(Font.FontFamily,18,FontStyle.Bold), Margin = new Padding(0,0,0,10) },0,0);
            tabs.Dock = DockStyle.Fill;
            BuildSplit(); BuildSend(); BuildJoin();
            layout.Controls.Add(tabs,0,1);
            var footer = new TableLayoutPanel { ColumnCount = 3, RowCount = 2, AutoSize = true, Dock = DockStyle.Fill };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            meter.Dock = DockStyle.Fill; meter.Height = 10; meter.Margin = new Padding(0,9,0,5);
            footer.Controls.Add(meter,0,0); footer.SetColumnSpan(meter,3);
            status.AutoSize = true; status.Anchor = AnchorStyles.Left; status.Text = "Chọn tệp để bắt đầu.";
            status.MaximumSize = new Size(395,0);
            footer.Controls.Add(status,0,1);
            openResult.Text = "Mở thư mục"; openResult.AutoSize = true; openResult.Enabled = false;
            openResult.Click += (s,e) => Guard(() => Process.Start("explorer.exe", "\"" + lastFolder + "\""));
            stop.Text = "Hủy"; stop.AutoSize = true; stop.Enabled = false;
            stop.Click += (s,e) => { if (cancellation != null) { cancellation.Cancel(); stop.Enabled = false; status.Text = "Đang hủy…"; } };
            footer.Controls.Add(openResult,1,1); footer.Controls.Add(stop,2,1); layout.Controls.Add(footer,0,2); Controls.Add(layout);
            FormClosing += (s,e) => {
                if (cancellation != null) { closeRequested = true; cancellation.Cancel(); e.Cancel = true; }
            };
        }

        TableLayoutPanel Page(string title)
        {
            var page = new TabPage(title) { UseVisualStyleBackColor = true, AutoScroll = true };
            var grid = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(10), ColumnCount = 3 };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            page.Controls.Add(grid); tabs.TabPages.Add(page); return grid;
        }

        void Field(TableLayoutPanel grid, string label, Control control, Action browse)
        {
            int row = grid.RowCount++;
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(2,6,12,6) },0,row);
            control.AccessibleName = label; control.Dock = DockStyle.Fill; control.Margin = new Padding(2,5,2,5);
            grid.Controls.Add(control,1,row);
            if (browse == null) { grid.SetColumnSpan(control,2); return; }
            var pick = new Button { Text = "Chọn…", AutoSize = true, Anchor = AnchorStyles.Right, AccessibleName = "Chọn " + label.ToLowerInvariant() };
            pick.Click += (s,e) => Guard(browse); grid.Controls.Add(pick,2,row);
        }

        void Note(TableLayoutPanel grid, string message)
        {
            int row = grid.RowCount++;
            var label = new Label { Text = message, Dock = DockStyle.Fill, AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(2,8,2,5) };
            grid.Controls.Add(label,0,row); grid.SetColumnSpan(label,3);
        }

        void ActionButton(TableLayoutPanel grid, string label, Action action)
        {
            int row = grid.RowCount++;
            var button = new Button { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Padding = new Padding(10,3,10,3), Margin = new Padding(2,12,2,4) };
            button.Click += (s,e) => Guard(action); grid.Controls.Add(button,0,row); grid.SetColumnSpan(button,3);
            // Enter activates the main action on the visible tab from any input field.
            if (tabs.TabCount == 1) AcceptButton = button;
            var page = grid.Parent;
            tabs.SelectedIndexChanged += (s,e) => { if (tabs.SelectedTab == page) AcceptButton = button; };
        }

        static void Options(ComboBox box, params string[] options)
        { box.DropDownStyle = ComboBoxStyle.DropDownList; box.Items.AddRange(options); box.SelectedIndex = 0; }

        const string ManifestFilter = "Bản kê HMK (*.hmk.json)|*.hmk.json|Tệp JSON (*.json)|*.json";
        void PickFile(TextBox box, string filter)
        {
            using (var dlg = new OpenFileDialog { Filter = filter, CheckFileExists = true })
                if (dlg.ShowDialog(this) == DialogResult.OK) box.Text = dlg.FileName;
        }
        void PickFolder(TextBox box, string prompt)
        {
            using (var dlg = new FolderBrowserDialog { Description = prompt, ShowNewFolderButton = true })
            {
                if (Directory.Exists(box.Text)) dlg.SelectedPath = box.Text;
                if (dlg.ShowDialog(this) == DialogResult.OK) box.Text = dlg.SelectedPath;
            }
        }
        void BuildSplit()
        {
            var grid = Page("Chia tệp");
            Field(grid,"Tệp nguồn",source,() => {
                PickFile(source,"Tất cả tệp (*.*)|*.*");
                if (!File.Exists(source.Text)) return;
                string basename = Path.GetFileNameWithoutExtension(source.Text);
                if (!Storage.ValidPrefix(basename)) basename = "HMK";
                if (prefix.Text.Length == 0) prefix.Text = basename;
                if (splitFolder.Text.Length == 0) splitFolder.Text = Path.Combine(Path.GetDirectoryName(source.Text),basename + "-parts");
            });
            prefix.MaxLength = 64;
            Field(grid,"Tên các phần",prefix,null);
            Field(grid,"Thư mục lưu",splitFolder,() => PickFolder(splitFolder,"Chọn nơi lưu bản kê và các phần"));
            size.Minimum = 1; size.Maximum = 4096; size.Value = 24; size.ThousandsSeparator = true;
            Field(grid,"MB mỗi phần",size,null);
            Options(strategy,"Dễ cập nhật · tối đa số MB đã chọn","Chia đều · đúng số MB, trừ phần cuối");
            Field(grid,"Kiểu chia",strategy,null);
            ActionButton(grid,"Chia tệp",() => {
                string file = Required(source,"Chọn tệp nguồn."), name = Required(prefix,"Nhập tên các phần."), dir = Required(splitFolder,"Chọn thư mục lưu.");
                long limit = (long)size.Value * Storage.MB; bool fixedSize = strategy.SelectedIndex == 1;
                Run("Đang chia tệp…",dir,work => {
                    Catalog data = Storage.Split(file,dir,name,limit,fixedSize,work);
                    return "Đã chia xong · " + data.parts.Count + " phần.";
                },() => { sendManifest.Text = joinManifest.Text = Storage.Current(Path.GetFullPath(dir),name); });
            });
        }
        void BuildSend()
        {
            var grid = Page("Xuất để gửi");
            Field(grid,"Bản kê hiện tại",sendManifest,() => PickFile(sendManifest,ManifestFilter));
            Field(grid,"Thư mục để gửi",sendFolder,() => PickFolder(sendFolder,"Chọn hoặc tạo một thư mục trống"));
            Options(sendMode,"Phần thay đổi từ lần chia trước","Toàn bộ các phần");
            Field(grid,"Nội dung gửi",sendMode,null);
            Note(grid,"Lần đầu gửi trọn bộ. Khi cập nhật, bên nhận chép các tệp mới vào thư mục bộ cũ rồi ghép lại.");
            ActionButton(grid,"Xuất để gửi",() => {
                string file = Required(sendManifest,"Chọn bản kê hiện tại."), dir = Required(sendFolder,"Chọn thư mục trống để gửi.");
                bool full = sendMode.SelectedIndex == 1;
                Run("Đang chuẩn bị các phần…",dir,work => {
                    int count = Storage.Export(file,dir,full,work);
                    return "Đã xuất bản kê và " + count + " phần để gửi.";
                },null);
            });
        }
        void BuildJoin()
        {
            var grid = Page("Ghép lại");
            Field(grid,"Bản kê",joinManifest,() => PickFile(joinManifest,ManifestFilter));
            Note(grid,"Đặt bản kê và các phần trong cùng thư mục. Mỗi phần sẽ được kiểm tra trước khi lưu tệp đã ghép.");
            ActionButton(grid,"Ghép và lưu…",() => {
                string file = Required(joinManifest,"Chọn tệp bản kê .hmk.json.");
                Catalog data = Catalog.Read(file);
                using (var dlg = new SaveFileDialog { Title = "Lưu tệp đã ghép", FileName = data.original,
                    Filter = "Tất cả tệp (*.*)|*.*", AddExtension = false, OverwritePrompt = true })
                {
                    if (dlg.ShowDialog(this) != DialogResult.OK) return;
                    string dest = dlg.FileName; bool replace = File.Exists(dest);
                    Run("Đang ghép và kiểm tra…",Path.GetDirectoryName(dest),work => {
                        Storage.Join(file,dest,replace,work); return "Đã ghép xong và kiểm tra SHA-256.";
                    },null);
                }
            });
        }
        static string Required(TextBox box, string message)
        {
            string value = box.Text.Trim();
            if (value.Length == 0) { box.Focus(); throw new ArgumentException(message); }
            return value;
        }
        void Guard(Action action)
        {
            try { action(); }
            catch (Exception ex) { MessageBox.Show(this,ex.Message,Text,MessageBoxButtons.OK,MessageBoxIcon.Warning); }
        }
        async void Run(string label, string outputFolder, Func<Work,string> task, Action success)
        {
            if (cancellation != null) return;
            cancellation = new CancellationTokenSource();
            tabs.Enabled = false; stop.Enabled = true; openResult.Enabled = false;
            meter.Value = 0; status.Text = label;
            int previousPercent = -1;
            var progress = new Progress<int>(percent => { if (cancellation != null) meter.Value = percent; });
            var work = new Work(cancellation.Token,(done,total) => {
                int percent = total == 0 ? 0 : (int)(100.0 * done / total);
                if (previousPercent != percent) { previousPercent = percent; ((IProgress<int>)progress).Report(percent); }
            });
            try
            {
                string result = await Task.Run(() => task(work));
                lastFolder = Path.GetFullPath(outputFolder); status.Text = result; meter.Value = 100;
                if (success != null) success();
            }
            catch (OperationCanceledException) { status.Text = "Đã hủy."; meter.Value = 0; }
            catch (Exception ex) { status.Text = "Tác vụ chưa hoàn tất."; meter.Value = 0; MessageBox.Show(this,ex.Message,Text,MessageBoxButtons.OK,MessageBoxIcon.Warning); }
            finally
            {
                cancellation.Dispose(); cancellation = null;
                tabs.Enabled = true; stop.Enabled = false; openResult.Enabled = lastFolder != null;
                if (closeRequested) Close();
            }
        }
    }
}
