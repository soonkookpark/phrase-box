using System.Text.Json;

namespace QuickPhrase;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Contains("--self-test")) { Environment.Exit(Storage.SelfTest()); return; }
        ApplicationConfiguration.Initialize();
        bool preview = args.Contains("--preview");
        using var instance = new Mutex(true, preview ? "Local\\QuickPhrase.Preview" : "Local\\QuickPhrase.Desktop", out bool first);
        if (!first)
        {
            if (InstanceActivation.NotifyExisting(preview)) return;
            try { if (!instance.WaitOne(0)) return; }
            catch (AbandonedMutexException) { }
        }
        try
        {
            using var form = new MainForm(preview);
            _ = form.Handle;
            using var activation = new InstanceActivation(form, preview, form.RestoreFromTray);
            Application.Run(form);
        }
        finally { instance.ReleaseMutex(); }
    }
}

public sealed class Phrase
{
    public string Title { get; set; } = "";
    public string Content { get; set; } = "";
}

internal static class Storage
{
    public static List<Phrase> Read(string path)
    {
        var result = JsonSerializer.Deserialize<List<Phrase>>(File.ReadAllText(path)) ?? throw new InvalidDataException("저장 형식이 올바르지 않습니다.");
        if (result.Any(p => p is null || string.IsNullOrWhiteSpace(p.Title) || string.IsNullOrWhiteSpace(p.Content))) throw new InvalidDataException("비어 있는 문구가 있습니다.");
        return result;
    }

    public static void Write(string path, List<Phrase> phrases)
    {
        string temp = path + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, phrases, new JsonSerializerOptions { WriteIndented = true });
                stream.Flush(true);
            }
            if (File.Exists(path)) File.Replace(temp, path, path + ".bak"); else File.Move(temp, path);
        }
        finally { try { if (File.Exists(temp)) File.Delete(temp); } catch { } }
    }

    public static int SelfTest()
    {
        string directory = Path.Combine(Path.GetTempPath(), "QuickPhrase-test-" + Guid.NewGuid());
        string path = Path.Combine(directory, "phrases.json");
        try
        {
            var original = new Phrase { Title = "한글 😊", Content = " 첫 줄\r\n둘째 줄\t " };
            Write(path, [original]);
            var loaded = Read(path);
            if (loaded.Count != 1 || loaded[0].Title != original.Title || loaded[0].Content != original.Content) return 1;
            Write(path, [new Phrase { Title = "수정", Content = "수정 내용" }]);
            if (Read(path)[0].Title != "수정" || Read(path + ".bak")[0].Content != original.Content) return 2;
            Write(path, []);
            if (Read(path).Count != 0) return 3;
            File.WriteAllText(path, "broken json");
            try { Read(path); return 4; } catch (JsonException) { }
            if (File.ReadAllText(path) != "broken json") return 5;
            File.WriteAllText(path, "[{\"Title\":\"\",\"Content\":\"x\"}]");
            try { Read(path); return 6; } catch (InvalidDataException) { }
            return 0;
        }
        catch { return 7; }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }
}

internal sealed class MainForm : AppWindow
{
    private readonly string dataPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "QuickPhrase", "phrases.json");
    private List<Phrase> phrases = [];
    private readonly bool previewMode;
    private readonly System.Windows.Forms.Timer feedback = new() { Interval = 1800 };
    private readonly Label count = new() { Dock = DockStyle.Fill, AutoEllipsis = true, Margin = Padding.Empty, TextAlign = ContentAlignment.MiddleRight, ForeColor = Theme.Muted };
    private readonly TextBox search = new() { PlaceholderText = "문구 검색", BorderStyle = BorderStyle.None, BackColor = Color.FromArgb(229, 229, 234), AccessibleName = "문구 검색" };
    private readonly PhraseViewport cards = new() { Dock = DockStyle.Fill, Padding = Padding.Empty, Margin = Padding.Empty, BackColor = Theme.Background };
    private readonly Label status = new() { Dock = DockStyle.Fill, ForeColor = Color.FromArgb(79, 90, 108), TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    private bool persistenceAvailable = true;
    private readonly Icon appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath)!;
    private readonly NotifyIcon tray;
    private readonly ContextMenuStrip trayMenu;
    private EditorForm? activeEditor;
    private bool exiting;
    private bool trayHintShown;

    public MainForm(bool preview = false)
    {
        previewMode = preview;
        Text = preview ? "문구보관함 · 디자인 미리보기" : "문구보관함";
        Icon = appIcon;
        trayMenu = new EasedMenu(); SoftMenus.Style(trayMenu);
        trayMenu.Items.Add("문구보관함 열기", null, (_, _) => RestoreFromTray());
        trayMenu.Items.Add(new ToolStripSeparator());
        trayMenu.Items.Add("완전히 종료", null, (_, _) => ExitFromTray());
        tray = new NotifyIcon { Icon = appIcon, Text = "문구보관함 · 더블클릭하여 열기", ContextMenuStrip = trayMenu, Visible = !preview };
        tray.DoubleClick += (_, _) => RestoreFromTray();
        AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("맑은 고딕", 10);
        ForeColor = Theme.Ink; BackColor = Theme.Background;
        ClientSize = new Size(420, 612); MinimumSize = new Size(360, 472);
        EnableOpacityControl();
        StartPosition = FormStartPosition.CenterScreen;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16, 18, 16, 10), RowCount = 6, ColumnCount = 1 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (var height in new float[] { 42, 34, 60 }) layout.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        var heading = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 2, RowCount = 1 };
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); heading.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 68));
        var add = Theme.Action("추가", 68); add.Dock = DockStyle.Fill; add.AccessibleName = "문구 추가"; add.Click += (_, _) => Edit(null);
        heading.Controls.Add(new Label { Text = "문구보관함", Font = new Font(Font.FontFamily, 23, FontStyle.Bold), Dock = DockStyle.Fill, Margin = Padding.Empty, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft }, 0, 0);
        heading.Controls.Add(add, 1, 0);
        layout.Controls.Add(heading, 0, 0);
        layout.Controls.Add(new Label { Text = "문구를 누르면 바로 복사돼요", ForeColor = Theme.Muted, Dock = DockStyle.Fill, Margin = Padding.Empty, TextAlign = ContentAlignment.MiddleLeft }, 0, 1);
        var searchSurface = new RoundPanel { BackColor = search.BackColor, Dock = DockStyle.Top, Height = 42, Margin = new Padding(0, 3, 0, 14), Radius = 12 };
        var searchIcon = new Label { Text = "\uE721", Font = new Font("Segoe Fluent Icons", 14), ForeColor = Theme.Muted, AutoSize = false, Size = new Size(30, 30), Location = new Point(10, 6), TextAlign = ContentAlignment.MiddleCenter };
        search.Location = new Point(45, 9); search.Width = 320;
        searchSurface.Controls.Add(searchIcon); searchSurface.Controls.Add(search);
        searchSurface.SizeChanged += (_, _) =>
        {
            int left = (int)Math.Round(45 * DeviceDpi / 96f), right = (int)Math.Round(14 * DeviceDpi / 96f);
            search.SetBounds(left, Math.Max(0, (searchSurface.ClientSize.Height - search.PreferredHeight) / 2), Math.Max(20, searchSurface.ClientSize.Width - left - right), search.PreferredHeight);
        };
        layout.Controls.Add(searchSurface, 0, 2);
        layout.Controls.Add(cards, 0, 3);
        var footer = new TableLayoutPanel { BackColor = Theme.Background, Dock = DockStyle.Fill, Margin = new Padding(0, 8, 0, 0), ColumnCount = 3, RowCount = 1 };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 58)); footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var pinLabel = new Label { Text = "항상 위에", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 8, 0), TextAlign = ContentAlignment.MiddleLeft, Font = new Font(Font, FontStyle.Bold) };
        var pin = new Toggle { Anchor = AnchorStyles.Left, Margin = Padding.Empty }; pin.CheckedChanged += (_, _) => TopMost = pin.Checked;
        footer.Controls.Add(pinLabel, 0, 0); footer.Controls.Add(pin, 1, 0); footer.Controls.Add(count, 2, 0); layout.Controls.Add(footer, 0, 4);
        status.Font = new Font("맑은 고딕", 9); status.TextAlign = ContentAlignment.MiddleCenter; status.ForeColor = Theme.Muted;
        layout.Controls.Add(status, 0, 5); ContentHost.Controls.Add(layout);
        SoftMenus.Attach(search);
        search.TextChanged += (_, _) => Render();
        cards.ClientSizeChanged += (_, _) => ResizeCards();
        feedback.Tick += (_, _) => { feedback.Stop(); foreach (var row in cards.Controls.OfType<RoundPanel>().SelectMany(p => p.Controls.OfType<PhraseRow>())) { row.Copied = false; row.Invalidate(); } status.Text = ""; };
        Shown += (_, _) => { LoadData(); Render(); };
        Resize += (_, _) => { if (!previewMode && WindowState == FormWindowState.Minimized) HideToTray(); };
    }

    private void HideToTray()
    {
        // A disabled owner has an active modal editor/message box. Keep it reachable.
        if (!Enabled || activeEditor is not null)
        {
            WindowState = FormWindowState.Normal;
            activeEditor?.Activate();
            return;
        }
        Hide();
        ShowInTaskbar = false;
        if (!trayHintShown)
        {
            trayHintShown = true;
            tray.ShowBalloonTip(2500, "문구보관함", "시계 옆 빨간 Q 아이콘을 더블클릭하면 다시 열립니다. 종료는 아이콘 우클릭 → 완전히 종료를 선택하세요.", ToolTipIcon.Info);
        }
    }

    internal void RestoreFromTray()
    {
        InstanceActivation.RestoreForm(this);
        if (activeEditor is { IsDisposed: false }) activeEditor.Activate();
        else foreach (Form child in OwnedForms) if (child.Visible) child.Activate();
    }

    private void ExitFromTray()
    {
        if (!Enabled || activeEditor is not null)
        {
            RestoreFromTray();
            tray.ShowBalloonTip(2500, "열려 있는 창을 확인해 주세요", "편집창은 저장 또는 취소하고, 확인창은 닫은 뒤 다시 종료해 주세요.", ToolTipIcon.Info);
            return;
        }
        exiting = true;
        Close();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!previewMode && !exiting && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            HideToTray();
        }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            feedback.Dispose();
            tray.Visible = false;
            tray.Dispose();
            trayMenu.Dispose();
            appIcon.Dispose();
        }
        base.Dispose(disposing);
    }


    private void LoadData()
    {
        if (previewMode)
        {
            phrases = [new() { Title = "첫 인사", Content = "안녕하세요.\r\n문의해 주셔서 감사합니다." }, new() { Title = "일정 확인", Content = "가능한 시간을 알려주시면\r\n일정을 조율하겠습니다." }, new() { Title = "자료 전달", Content = "요청하신 자료를 전달드립니다.\r\n확인 부탁드립니다." }, new() { Title = "마무리 인사", Content = "감사합니다.\r\n좋은 하루 보내세요." }];
            return;
        }
        if (!File.Exists(dataPath)) return;
        try
        {
            phrases = Storage.Read(dataPath);
        }
        catch (Exception ex)
        {
            phrases = [];
            persistenceAvailable = false;
            AppAlert.ShowAlert(this, "저장 파일을 확인해 주세요", "문구를 읽지 못했어요. 원본을 보호하기 위해 이번 실행에서는 변경할 수 없습니다.", "파일: " + dataPath + "\r\n\r\n" + ex.Message);
        }
    }

    private bool Save(List<Phrase> next)
    {
        if (!persistenceAvailable) { AppAlert.ShowAlert(this, "지금은 저장할 수 없어요", "저장 파일을 확인한 뒤 앱을 다시 실행해 주세요. 원본 파일은 변경되지 않았습니다."); return false; }
        try
        {
            if (!previewMode) Storage.Write(dataPath, next);
            phrases = next;
            return true;
        }
        catch (Exception ex)
        {
            AppAlert.ShowAlert(this, "저장하지 못했어요", "변경 전 문구는 그대로 유지됩니다. 잠시 후 다시 시도해 주세요.", ex.Message);
            return false;
        }
    }

    private void Render()
    {
        feedback.Stop(); cards.SuspendLayout();
        while (cards.Controls.Count > 0) cards.Controls[0].Dispose();
        string query = search.Text.Trim();
        var visible = phrases.Where(p => p.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase) || p.Content.Contains(query, StringComparison.CurrentCultureIgnoreCase)).ToList();
        int rowHeight = (int)Math.Round(84 * DeviceDpi / 96f);
        var group = new RoundPanel { Height = Math.Max(rowHeight, visible.Count * rowHeight), BackColor = Color.White, Margin = Padding.Empty, Radius = 14 };
        for (int i = 0; i < visible.Count; i++)
        {
            var phrase = visible[i];
            var row = new PhraseRow(phrase) { Location = new Point(0, i * rowHeight), Height = rowHeight, Last = i == visible.Count - 1 };
            row.Enter += (_, _) => cards.EnsureRowVisible(row);
            row.CopyRequested += (_, _) => Copy(phrase);
            row.EditRequested += (_, _) => Edit(phrase);
            row.DeleteRequested += (_, _) => Delete(phrase);
            row.ActionsOpening += (_, _) =>
            {
                feedback.Stop(); status.Text = "";
                foreach (var other in group.Controls.OfType<PhraseRow>()) { other.Copied = false; if (!ReferenceEquals(other, row)) other.CloseActions(); }
            };
            group.Controls.Add(row);
        }
        if (visible.Count == 0) group.Controls.Add(new Label { Text = phrases.Count == 0 ? "아직 저장한 문구가 없어요.\n‘추가’로 첫 문구를 저장하세요." : "검색 결과가 없습니다.", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Theme.Muted });
        cards.Controls.Add(group);
        ResizeCards(); cards.ResumeLayout();
        count.Text = query.Length == 0 ? $"{phrases.Count}개의 문구" : $"{visible.Count} / {phrases.Count}개";
        status.Text = persistenceAvailable ? "" : "저장 파일 확인 필요 · 원본 보호 중";
    }

    private void ResizeCards() => cards.ArrangeContent();

    private void Copy(Phrase phrase)
    {
        try
        {
            Clipboard.SetDataObject(phrase.Content, true, 5, 80);
            foreach (var row in cards.Controls.OfType<RoundPanel>().SelectMany(p => p.Controls.OfType<PhraseRow>())) { row.CloseActions(); row.Copied = ReferenceEquals(row.Phrase, phrase); row.Invalidate(); }
            status.Text = "클립보드에 복사했어요"; status.ForeColor = Theme.Blue;
            feedback.Stop(); feedback.Start();
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or System.Threading.ThreadStateException)
        { status.Text = "복사하지 못했어요. 잠시 후 다시 눌러 주세요."; }
    }

    private void Edit(Phrase? original)
    {
        if (!persistenceAvailable) { Save(phrases); return; }
        using var editor = new EditorForm(original);
        editor.Icon = appIcon;
        activeEditor = editor;
        DialogResult result;
        try { result = editor.ShowDialog(this); }
        finally { activeEditor = null; }
        if (result != DialogResult.OK) return;
        var next = new List<Phrase>(phrases);
        if (original is null) next.Add(editor.Result!); else next[next.IndexOf(original)] = editor.Result!;
        if (Save(next)) { Render(); status.Text = "✓ 문구를 저장했습니다."; }
    }

    private void Delete(Phrase phrase)
    {
        if (AppAlert.ShowAlert(this, "문구를 삭제할까요?", $"‘{phrase.Title}’ 문구가 보관함에서 삭제됩니다.", destructive: true) != DialogResult.Yes) return;
        var next = new List<Phrase>(phrases); next.Remove(phrase);
        if (Save(next)) { Render(); status.Text = "문구를 삭제했습니다."; }
    }
}

internal sealed class EditorForm : AppWindow
{
    public Phrase? Result { get; private set; }
    private readonly TextSurface titleField = new();
    private readonly TextSurface contentField = new(true);
    private readonly Label validation = new() { Dock = DockStyle.Fill, ForeColor = Color.FromArgb(215, 45, 38), Margin = Padding.Empty, UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft };
    public EditorForm(Phrase? original)
    {
        Text = original is null ? "문구 추가" : "문구 수정";
        EnableDialogEntry();
        BackColor = Theme.Background; ForeColor = Theme.Ink; AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("맑은 고딕", 10); ClientSize = new Size(460, 550); MinimumSize = new Size(400, 500);
        StartPosition = FormStartPosition.CenterParent; MinimizeBox = false; MaximizeBox = false; ShowInTaskbar = false;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(22, 8, 22, 18), ColumnCount = 1, RowCount = 9 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        foreach(float h in new float[] {44,32,26,58,32}) layout.RowStyles.Add(new RowStyle(SizeType.Absolute,h));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,30));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,58));
        layout.Controls.Add(new Label { Text = Text, Font = new Font(Font.FontFamily,22,FontStyle.Bold), Dock=DockStyle.Fill, Margin=Padding.Empty },0,0);
        layout.Controls.Add(new Label { Text="자주 쓰는 문구를 간편하게 보관하세요.", ForeColor=Theme.Muted,Dock=DockStyle.Fill,Margin=Padding.Empty },0,1);
        layout.Controls.Add(new Label {Text="문구 이름",Dock=DockStyle.Fill,Margin=Padding.Empty},0,2);
        titleField.Dock=DockStyle.Fill;titleField.Margin=new Padding(0,0,0,8);
        titleField.Input.Text=original?.Title??""; titleField.Input.PlaceholderText="예: 이메일 인사말";titleField.Input.AccessibleName="문구 이름";
        layout.Controls.Add(titleField,0,3);
        layout.Controls.Add(new Label {Text="복사할 내용",Dock=DockStyle.Fill,Margin=new Padding(0,5,0,0)},0,4);
        contentField.Dock=DockStyle.Fill;contentField.Margin=Padding.Empty;contentField.Input.Text=original?.Content??"";contentField.Input.PlaceholderText="복사해서 사용할 내용을 입력하세요.";contentField.Input.AccessibleName="복사할 내용";
        layout.Controls.Add(contentField,0,5);layout.Controls.Add(validation,0,6);
        var buttons=new FlowLayoutPanel {Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft,WrapContents=false,Margin=Padding.Empty,Padding=new Padding(0,10,0,0)};
        var save=Theme.Action("저장",104);save.Height=42;save.BackColor=Theme.Blue;save.ForeColor=Color.White;save.Margin=new Padding(10,0,0,0);save.Click+=(_,_)=>SaveInput();
        var cancel=Theme.Action("취소",104);cancel.Height=42;cancel.BackColor=Color.FromArgb(229,229,235);cancel.DialogResult=DialogResult.Cancel;
        buttons.Controls.AddRange([save,cancel]);layout.Controls.Add(buttons,0,7);ContentHost.Controls.Add(layout);CancelButton=cancel;
        titleField.Input.TextChanged+=(_,_)=>ClearValidation();contentField.Input.TextChanged+=(_,_)=>ClearValidation();
        Shown+=(_,_)=>titleField.Input.Focus();
    }
    private void ClearValidation() {validation.Text="";titleField.Invalid=contentField.Invalid=false;titleField.Invalidate();contentField.Invalidate();}
    private void SaveInput()
    {
        bool noTitle=string.IsNullOrWhiteSpace(titleField.Input.Text),noContent=string.IsNullOrWhiteSpace(contentField.Input.Text);
        if(noTitle||noContent) {validation.Text=noTitle?"문구 이름을 입력해 주세요.":"복사할 내용을 입력해 주세요.";titleField.Invalid=noTitle;contentField.Invalid=noContent;titleField.Invalidate();contentField.Invalidate();(noTitle?titleField.Input:contentField.Input).Focus();return;}
        Result=new Phrase {Title=titleField.Input.Text.Trim(),Content=contentField.Input.Text};DialogResult=DialogResult.OK;
    }
    protected override bool ProcessCmdKey(ref Message msg,Keys keyData) {if(keyData==(Keys.Control|Keys.Enter)){SaveInput();return true;}return base.ProcessCmdKey(ref msg,keyData);}
}
