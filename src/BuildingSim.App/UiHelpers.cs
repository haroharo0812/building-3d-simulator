namespace BuildingSim.App;

/// <summary>コンボボックスの項目 (表示名 + 値)。</summary>
sealed record Item<T>(string Text, T Value)
{
    public override string ToString() => Text;
}

static class Ui
{
    public static readonly Font Font = new("Yu Gothic UI", 9f);

    public static ComboBox Combo<T>(IEnumerable<Item<T>> items, int width = 170)
    {
        var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = width, Font = Font };
        foreach (var i in items) c.Items.Add(i);
        if (c.Items.Count > 0) c.SelectedIndex = 0;
        return c;
    }

    public static ComboBox Combo(params string[] items)
    {
        var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 130, Font = Font };
        c.Items.AddRange(items);
        if (items.Length > 0) c.SelectedIndex = 0;
        return c;
    }

    public static T Value<T>(this ComboBox c) => ((Item<T>)c.SelectedItem!).Value;

    public static void Select<T>(this ComboBox c, T value)
    {
        for (int i = 0; i < c.Items.Count; i++)
            if (c.Items[i] is Item<T> it && EqualityComparer<T>.Default.Equals(it.Value, value)) { c.SelectedIndex = i; return; }
    }

    public static NumericUpDown Num(decimal min, decimal max, decimal value, int decimals = 1, decimal inc = 1, int width = 90) => new()
    {
        Minimum = min, Maximum = max, Value = Math.Clamp(value, min, max), DecimalPlaces = decimals, Increment = inc, Width = width,
        Font = Font, TextAlign = HorizontalAlignment.Right,
    };

    public static void Set(this NumericUpDown n, double v) => n.Value = Math.Clamp((decimal)Math.Round(v, n.DecimalPlaces), n.Minimum, n.Maximum);
    public static double D(this NumericUpDown n) => (double)n.Value;

    public static Button Button(string text, EventHandler onClick, int width = 0)
    {
        // FlatStyle.Standard のまま (Flat にすると自動操作の BM_CLICK に反応しなくなるため)
        var b = new Button { Text = text, AutoSize = width == 0, Font = Font, Height = 28, Margin = new Padding(3, 2, 3, 2) };
        if (width > 0) b.Width = width;
        b.Click += onClick;
        return b;
    }

    public static Label Label(string text, bool bold = false) => new()
    {
        Text = text, AutoSize = true, Font = bold ? new Font("Yu Gothic UI", 9f, FontStyle.Bold) : Font,
        Margin = new Padding(3, 7, 3, 3),
    };

    /// <summary>上部の操作バー (横並び・折り返しあり)。</summary>
    public static FlowLayoutPanel Bar(params Control[] controls)
    {
        var f = new FlowLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true,
            Padding = new Padding(4, 3, 4, 3), BackColor = Color.FromArgb(0xF4, 0xF6, 0xF8),
        };
        foreach (var c in controls)
        {
            if (c is ComboBox or NumericUpDown or CheckBox) c.Margin = new Padding(2, 4, 8, 2);
            f.Controls.Add(c);
        }
        return f;
    }

    public static ListView List(params (string Header, int Width)[] columns)
    {
        var lv = new ListView { View = View.Details, FullRowSelect = true, GridLines = true, Font = Font, HeaderStyle = ColumnHeaderStyle.Nonclickable };
        foreach (var (h, w) in columns) lv.Columns.Add(h, w, w < 90 ? HorizontalAlignment.Right : HorizontalAlignment.Left);
        return lv;
    }

    public static string? SaveDialog(string filter, string fileName)
    {
        using var d = new SaveFileDialog { Filter = filter, FileName = fileName, InitialDirectory = OutputDir };
        return d.ShowDialog() == DialogResult.OK ? d.FileName : null;
    }

    /// <summary>既定の保存先 (マイドキュメント\BuildingSim)。</summary>
    public static string OutputDir
    {
        get
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "BuildingSim");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }
}
