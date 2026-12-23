using System.Xml.Linq;

namespace RibbonEditor;

sealed partial class Editor
{
    private const int UndoLimit = 100;
    private sealed record Revision(XDocument Xml, int Section, int Item, string Description);
    private readonly List<Revision> history = [];
    private int position;
    private XDocument? savedXml;
    private readonly Button undoButton = new();
    private readonly Button redoButton = new();
    private readonly Button undoList = new();
    private readonly Button redoList = new();
    private readonly HistoryMenu historyMenu = new();

    private sealed class HistoryMenu : ToolStripDropDown, IMessageFilter
    {
        private const int PageSize = 15;
        private readonly ListBox rows = new()
        {
            BorderStyle = BorderStyle.None, IntegralHeight = false,
            DrawMode = DrawMode.OwnerDrawFixed, SelectionMode = SelectionMode.One
        };
        private readonly Label heading = new() { TextAlign = ContentAlignment.MiddleCenter };
        private readonly Label footer = new() { TextAlign = ContentAlignment.MiddleCenter, BackColor = SystemColors.Control };
        private readonly ToolStripControlHost host;
        private readonly ToolTip hint = new();
        private readonly System.Windows.Forms.Timer edgeTimer = new();
        private int edgeDirection;
        private int highlighted;
        private int wheelDelta;
        private string verb = "";
        private Action<int>? apply;

        public HistoryMenu()
        {
            Padding = new Padding(1);
            var panel = new Panel { BackColor = SystemColors.Window, ForeColor = SystemColors.WindowText };
            panel.Controls.AddRange([heading, rows, footer]);
            host = new ToolStripControlHost(panel) { AutoSize = false, Margin = Padding.Empty, Padding = Padding.Empty };
            Items.Add(host);
            rows.DrawItem += DrawRow;
            edgeTimer.Tick += (_, _) => ScrollAtEdge();
            rows.MouseMove += (_, e) =>
            {
                Hover(e.Location);
                int edge = rows.ItemHeight / 3;
                SetEdge(e.Y < edge ? -1 : e.Y >= rows.ClientSize.Height - edge ? 1 : 0);
            };
            heading.MouseMove += (_, _) => SetEdge(-1);
            footer.MouseMove += (_, _) => SetEdge(1);
            foreach (Control area in new Control[] { heading, rows, footer })
                area.MouseLeave += (_, _) => { SetEdge(0); Highlight(0); };
            rows.MouseDown += (_, _) => SetEdge(0);
            rows.MouseClick += (_, e) =>
            {
                if (e.Button == MouseButtons.Left) Choose(rows.IndexFromPoint(e.Location) + 1);
            };
        }

        public void Open(Button arrow, string title, string[] actions, Action<int> choose)
        {
            verb = title;
            apply = choose;
            heading.Text = $"{verb} до выбранной строки включительно";
            rows.AccessibleName = heading.Text;
            rows.ItemHeight = Font.Height + LogicalToDeviceUnits(7);
            rows.BeginUpdate();
            rows.Items.Clear();
            rows.Items.AddRange(actions);
            rows.TopIndex = 0;
            rows.EndUpdate();
            int margin = LogicalToDeviceUnits(16);
            int width = Math.Max(TextRenderer.MeasureText(heading.Text, Font).Width,
                actions.Max(text => TextRenderer.MeasureText(text, Font).Width) + SystemInformation.VerticalScrollBarWidth);
            width = Math.Min(width + margin, Screen.FromControl(arrow).WorkingArea.Width * 2 / 3);
            int bar = Font.Height + LogicalToDeviceUnits(12);
            heading.SetBounds(0, 0, width, bar);
            rows.SetBounds(0, bar, width, rows.ItemHeight * Math.Min(PageSize, actions.Length));
            footer.SetBounds(0, rows.Bottom, width, bar);
            host.Size = new Size(width, footer.Bottom);
            Highlight(0);
            Show(arrow, new Point(arrow.Width, arrow.Height), ToolStripDropDownDirection.BelowLeft);
        }

        private void DrawRow(object? sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            bool active = e.Index < highlighted;
            e.Graphics.FillRectangle(active ? SystemBrushes.Highlight : SystemBrushes.Window, e.Bounds);
            var bounds = Rectangle.Inflate(e.Bounds, -LogicalToDeviceUnits(5), 0);
            TextRenderer.DrawText(e.Graphics, (string)rows.Items[e.Index], rows.Font, bounds,
                active ? SystemColors.HighlightText : SystemColors.WindowText,
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }

        private void Hover(Point point) =>
            Highlight(rows.ClientRectangle.Contains(point) ? rows.IndexFromPoint(point) + 1 : 0);

        private void SetEdge(int direction)
        {
            if (!Visible || rows.Items.Count <= PageSize || MouseButtons != MouseButtons.None ||
                (direction < 0 && rows.TopIndex == 0) ||
                (direction > 0 && rows.TopIndex + PageSize >= rows.Items.Count))
                direction = 0;
            if (edgeDirection == direction) return;
            edgeDirection = direction;
            edgeTimer.Stop();
            if (direction == 0) return;
            edgeTimer.Interval = 400;
            edgeTimer.Start();
        }

        private void ScrollAtEdge()
        {
            if (edgeDirection == 0) return;
            edgeTimer.Interval = 120;
            rows.TopIndex += edgeDirection;
            Highlight(rows.TopIndex + (edgeDirection < 0 ? 1 : PageSize));
            SetEdge(edgeDirection);
        }

        private void Highlight(int count)
        {
            if (highlighted == count && footer.Text.Length > 0) return;
            highlighted = count;
            string noun = (count % 100) switch
            {
                >= 11 and <= 14 => "действий",
                _ when count % 10 == 1 => "действие",
                _ when count % 10 is 2 or 3 or 4 => "действия",
                _ => "действий"
            };
            footer.Text = count == 0 ? "Выберите действие" : $"{verb} {count} {noun}";
            var text = count == 0 ? "" : (string)rows.Items[count - 1];
            hint.SetToolTip(rows, TextRenderer.MeasureText(text, rows.Font).Width > rows.ClientSize.Width - 10 ? text : "");
            rows.Invalidate();
        }

        private void Choose(int count)
        {
            if (count > 0 && count <= rows.Items.Count) apply?.Invoke(count);
        }

        protected override void OnOpened(EventArgs e)
        {
            base.OnOpened(e);
            Application.AddMessageFilter(this);
        }

        protected override void OnClosed(ToolStripDropDownClosedEventArgs e)
        {
            SetEdge(0);
            Application.RemoveMessageFilter(this);
            wheelDelta = 0;
            Highlight(0);
            apply = null;
            base.OnClosed(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Application.RemoveMessageFilter(this);
                edgeTimer.Dispose();
                hint.Dispose();
            }
            base.Dispose(disposing);
        }

        // The popup does not take focus, so wheel messages may target the editor.
        public bool PreFilterMessage(ref Message m)
        {
            const int WM_MOUSEWHEEL = 0x020A;
            if (!Visible || m.Msg != WM_MOUSEWHEEL) return false;
            var screen = new Point(unchecked((int)m.LParam));
            if (!Bounds.Contains(screen)) return false;
            ScrollRows(unchecked((short)(m.WParam >> 16)), rows.PointToClient(screen));
            return true;
        }

        private void ScrollRows(int delta, Point point)
        {
            SetEdge(0);
            wheelDelta += delta;
            int ticks = wheelDelta / SystemInformation.MouseWheelScrollDelta;
            wheelDelta %= SystemInformation.MouseWheelScrollDelta;
            int lines = SystemInformation.MouseWheelScrollLines;
            int last = Math.Max(0, rows.Items.Count - PageSize);
            rows.TopIndex = Math.Clamp(rows.TopIndex - ticks * (lines < 0 ? PageSize : lines), 0, last);
            Hover(point);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            SetEdge(0);
            if (keyData == Keys.Enter && highlighted > 0)
            {
                Choose(highlighted);
                return true;
            }
            int count = keyData switch
            {
                Keys.Up => highlighted == 0 ? rows.Items.Count : highlighted - 1,
                Keys.Down => highlighted + 1,
                Keys.Home => 1,
                Keys.End => rows.Items.Count,
                Keys.PageUp => highlighted - PageSize,
                Keys.PageDown => highlighted + PageSize,
                _ => int.MinValue
            };
            if (count == int.MinValue) return base.ProcessCmdKey(ref msg, keyData);
            count = Math.Clamp(count, 1, rows.Items.Count);
            rows.SelectedIndex = count - 1;
            Highlight(count);
            return true;
        }
    }

    private Control HistoryBar()
    {
        var bar = new FlowLayoutPanel
        {
            Dock = DockStyle.Right, AutoSize = true, WrapContents = false,
            BackColor = Navy, Padding = new Padding(0, 2, 6, 0)
        };
        void AddPair(string title, string shortcut, Button button, Button arrow, int direction)
        {
            bar.Controls.Add(Action(title, () => StepHistory(direction), button));
            bar.Controls.Add(Action("▼", () => ShowHistory(arrow, direction), arrow));
            button.Margin = new Padding(3, 3, 0, 3);
            arrow.Margin = new Padding(0, 3, 3, 3);
            arrow.AutoSize = false;
            arrow.Size = new Size(26, button.PreferredSize.Height);
            arrow.AccessibleName = title + " несколько действий";
            tips.SetToolTip(button, $"{title} изменение ленты ({shortcut})");
            tips.SetToolTip(arrow, arrow.AccessibleName);
        }
        AddPair("Отменить", "Ctrl+Z", undoButton, undoList, -1);
        AddPair("Повторить", "Ctrl+Y", redoButton, redoList, 1);
        return bar;
    }

    private void ShowHistory(Button arrow, int direction)
    {
        int count = direction < 0 ? position : history.Count - position - 1;
        if (count == 0) return;
        var actions = new string[count];
        for (int step = 1; step <= count; step++)
        {
            var revision = history[position + direction * step + (direction < 0 ? 1 : 0)];
            actions[step - 1] = $"{step}.  {revision.Description.ReplaceLineEndings(" ").Trim()}";
        }
        historyMenu.Open(arrow, direction < 0 ? "Отменить" : "Повторить", actions, step => StepHistory(direction * step));
    }

    private string HistoryLabel(XElement element) =>
        element.Name == "Separator" ? "разделитель" : $"«{ButtonLabel(element)}»";

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == (Keys.Control | Keys.Z) || keyData == (Keys.Control | Keys.Y))
        {
            if (Control.FromHandle(msg.HWnd) is TextBoxBase { CanUndo: true })
                return base.ProcessCmdKey(ref msg, keyData);
            StepHistory(keyData == (Keys.Control | Keys.Z) ? -1 : 1);
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private static int IndexOf(XElement? element) => element?.ElementsBeforeSelf().Count() ?? -1;

    private Revision Snapshot(string description) => new(new XDocument(document), IndexOf(tab), IndexOf(item), description);

    // Navigation is free. Capture the selection just before the first mutation of an edit.
    private void RememberSelection(object? sender, XObjectChangeEventArgs e)
    {
        document.Changing -= RememberSelection;
        history[position] = history[position] with { Section = IndexOf(tab), Item = IndexOf(item) };
    }

    private void ResetHistory()
    {
        history.Clear();
        history.Add(Snapshot(""));
        position = 0;
        savedXml = dirty ? null : history[0].Xml;
        UpdateHistory();
    }

    private void MarkSaved()
    {
        savedXml = history[position].Xml;
        dirty = false;
    }

    private void UpdateHistory()
    {
        document.Changing -= RememberSelection;
        document.Changing += RememberSelection;
        dirty = history[position].Xml != savedXml;
        historyMenu.Close();
        undoList.Enabled = undoButton.Enabled = position > 0;
        redoList.Enabled = redoButton.Enabled = position + 1 < history.Count;
    }

    private void RecordEdit(string description)
    {
        if (!XNode.DeepEquals(document, history[position].Xml))
        {
            history.RemoveRange(position + 1, history.Count - position - 1);
            history.Add(Snapshot(description));
            if (history.Count > UndoLimit + 1) history.RemoveAt(0);
            position = history.Count - 1;
        }
        UpdateHistory();
    }

    private void StepHistory(int delta)
    {
        int next = position + delta;
        if (next < 0 || next >= history.Count) return;
        ClearMenu();
        locationsMenu.Close();
        document.Changing -= RememberSelection;
        position = next;
        var state = history[position];
        document = new XDocument(state.Xml);
        var root = document.Root!;
        tab = root.Name.LocalName == "Tab" ? root : root.Elements().ElementAtOrDefault(state.Section);
        item = tab?.Elements().ElementAtOrDefault(state.Item);
        UpdateHistory();
        RefreshAfterEdit(delta < 0 ? $"Отменено действий — {-delta}" : $"Повторено действий — {delta}");
        if (item != null) RevealLocation(new CommandMatch(item, item));
    }
}
