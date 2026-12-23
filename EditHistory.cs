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
    private readonly HistoryMenu historyMenu = new() { ShowImageMargin = false };

    private sealed class HistoryMenu : ContextMenuStrip
    {
        private int highlighted;

        public string Verb { get; set; } = "";

        public HistoryMenu() => Renderer = new RangeRenderer(this);

        private int FooterHeight => Font.Height + LogicalToDeviceUnits(12);
        protected override Padding DefaultPadding => base.DefaultPadding with
        {
            Bottom = base.DefaultPadding.Bottom + FooterHeight
        };

        public override Rectangle DisplayRectangle
        {
            get
            {
                var area = base.DisplayRectangle;
                // With scroll arrows WinForms replaces the bottom padding with the arrow height.
                if (area.Top > Padding.Top) area.Height = Math.Max(0, area.Height - FooterHeight);
                return area;
            }
        }

        private string FooterText
        {
            get
            {
                if (highlighted == 0) return "Выберите действие";
                string noun = (highlighted % 100) switch
                {
                    >= 11 and <= 14 => "действий",
                    _ when highlighted % 10 == 1 => "действие",
                    _ when highlighted % 10 is 2 or 3 or 4 => "действия",
                    _ => "действий"
                };
                return $"{Verb} {highlighted} {noun}";
            }
        }

        private Rectangle FooterBounds => new(1, DisplayRectangle.Bottom, ClientSize.Width - 2, FooterHeight);

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var footer = FooterBounds;
            e.Graphics.FillRectangle(SystemBrushes.Control, footer);
            e.Graphics.DrawLine(SystemPens.ControlDark, footer.Left, footer.Top, footer.Right - 1, footer.Top);
            TextRenderer.DrawText(e.Graphics, FooterText, Font, footer, SystemColors.ControlText,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }

        private void Highlight(ToolStripItem? row)
        {
            // Item zero is the heading. The remaining indices are step counts.
            int count = row is { Enabled: true } ? Math.Max(0, Items.IndexOf(row)) : 0;
            if (highlighted == count) return;
            highlighted = count;
            Invalidate();
        }

        // Scrolled items can still receive clicks outside the visible list.
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (!FooterBounds.Contains(e.Location)) base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (!FooterBounds.Contains(e.Location)) base.OnMouseUp(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (FooterBounds.Contains(e.Location))
            {
                Highlight(null);
                return;
            }
            base.OnMouseMove(e);
            Highlight(GetItemAt(e.Location));
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            Highlight(FooterBounds.Contains(e.Location) ? null : GetItemAt(e.Location));
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            Highlight(null);
        }

        protected override void OnClosed(ToolStripDropDownClosedEventArgs e)
        {
            Highlight(null);
            base.OnClosed(e);
        }

        private sealed class RangeRenderer(HistoryMenu menu) : ToolStripProfessionalRenderer
        {
            private bool InRange(ToolStripItem item) =>
                menu.highlighted > 0 && menu.Items.IndexOf(item) is > 0 and var index && index <= menu.highlighted;

            protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
            {
                if (InRange(e.Item))
                    e.Graphics.FillRectangle(SystemBrushes.Highlight, new Rectangle(Point.Empty, e.Item.Size));
                else base.OnRenderMenuItemBackground(e);
            }

            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                if (InRange(e.Item)) e.TextColor = SystemColors.HighlightText;
                base.OnRenderItemText(e);
            }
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
        while (historyMenu.Items.Count > 0) historyMenu.Items[0].Dispose();
        int count = direction < 0 ? position : history.Count - position - 1;
        if (count == 0) return;
        var verb = direction < 0 ? "Отменить" : "Повторить";
        historyMenu.Verb = verb;
        historyMenu.Items.Add(new ToolStripMenuItem($"{verb} до выбранной строки включительно") { Enabled = false });
        for (int step = 1; step <= count; step++)
        {
            int delta = direction * step;
            // Each description belongs to the transition into its revision.
            var revision = history[position + delta + (direction < 0 ? 1 : 0)];
            var text = revision.Description.ReplaceLineEndings(" ").Trim();
            var caption = text.Length > 72 ? text[..71] + "…" : text;
            historyMenu.Items.Add(new ToolStripMenuItem($"{step}.  {caption.Replace("&", "&&")}", null,
                (_, _) => StepHistory(delta)) { ToolTipText = text });
        }
        historyMenu.Show(arrow, new Point(arrow.Width, arrow.Height), ToolStripDropDownDirection.BelowLeft);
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
