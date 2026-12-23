using System.Xml.Linq;

namespace RibbonEditor;

sealed partial class Editor
{
    private const int UndoLimit = 100;
    private sealed record Revision(XDocument Xml, int Section, int Item);
    private readonly List<Revision> history = [];
    private int position;
    private XDocument? savedXml;
    private readonly Button undoButton = new();
    private readonly Button redoButton = new();

    private Control HistoryBar()
    {
        var bar = new FlowLayoutPanel
        {
            Dock = DockStyle.Right, AutoSize = true, WrapContents = false,
            BackColor = Navy, Padding = new Padding(0, 2, 6, 0)
        };
        bar.Controls.Add(Action("Отменить", () => StepHistory(-1), undoButton));
        bar.Controls.Add(Action("Повторить", () => StepHistory(1), redoButton));
        tips.SetToolTip(undoButton, "Отменить изменение ленты (Ctrl+Z)");
        tips.SetToolTip(redoButton, "Повторить изменение ленты (Ctrl+Y)");
        return bar;
    }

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

    private Revision Snapshot() => new(new XDocument(document), IndexOf(tab), IndexOf(item));

    // Navigation is free. Capture the selection just before the first mutation of an edit.
    private void RememberSelection(object? sender, XObjectChangeEventArgs e)
    {
        document.Changing -= RememberSelection;
        history[position] = history[position] with { Section = IndexOf(tab), Item = IndexOf(item) };
    }

    private void ResetHistory()
    {
        history.Clear();
        history.Add(Snapshot());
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
        undoButton.Enabled = position > 0;
        redoButton.Enabled = position + 1 < history.Count;
    }

    private void RecordEdit()
    {
        if (!XNode.DeepEquals(document, history[position].Xml))
        {
            history.RemoveRange(position + 1, history.Count - position - 1);
            history.Add(Snapshot());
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
        RefreshAfterEdit(delta < 0 ? "Изменение отменено" : "Изменение повторено");
        if (item != null) RevealLocation(new CommandMatch(item, item));
    }
}
