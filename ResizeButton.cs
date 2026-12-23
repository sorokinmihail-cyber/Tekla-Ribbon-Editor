using System.Xml.Linq;

namespace RibbonEditor;

sealed partial class Editor
{
    private sealed class ResizeButton(Editor owner, XElement element) : Button
    {
        public XElement Element => element;
        private Point edge;
        private Point start;
        private Dictionary<XElement, Rectangle>? pending;

        private Point EdgeAt(Point point)
        {
            if (element.Name == "Separator") return Point.Empty;
            int horizontal = point.X < 5 ? -1 : point.X >= Width - 5 ? 1 : 0;
            int vertical = point.Y < 5 ? -1 : point.Y >= Height - 5 ? 1 : 0;
            if (element.Parent?.Name == "QuickAccessToolbar") vertical = 0;
            return new Point(horizontal, vertical);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) edge = EdgeAt(e.Location);
            if (edge.IsEmpty) { base.OnMouseDown(e); return; }
            Focus();
            start = PointToScreen(e.Location);
            Capture = true;
        }

        protected override void OnClick(EventArgs e)
        {
            if (edge.IsEmpty) base.OnClick(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (edge.IsEmpty)
            {
                var hit = EdgeAt(e.Location);
                Cursor = hit.IsEmpty ? Cursors.Default : hit.X == 0 ? Cursors.SizeNS :
                    hit.Y == 0 ? Cursors.SizeWE : hit.X == hit.Y ? Cursors.SizeNWSE : Cursors.SizeNESW;
                base.OnMouseMove(e);
                return;
            }
            var point = PointToScreen(e.Location);
            var dx = (int)Math.Round((point.X - start.X) / (double)CellWidth);
            var dy = (int)Math.Round((point.Y - start.Y) / (double)CellHeight);
            var old = RibbonFile.Bounds(element);
            var width = Math.Clamp(old.Width + edge.X * dx, 1, 2000 - old.X);
            var rows = element.Parent?.Name == "QuickAccessToolbar" ? 1 : 4;
            var height = Math.Clamp(old.Height + edge.Y * dy, 1, rows);
            var x = edge.X < 0 ? Math.Max(0, old.Right - width) : old.X;
            var y = Math.Clamp(edge.Y < 0 ? old.Bottom - height : old.Top, 0, rows - height);
            var proposed = new Rectangle(x, y, width, height);
            if (pending != null && pending[element] == proposed) return;
            var plan = ResizeLayout(element, proposed, rows);
            if (plan == null) return;
            pending = plan;
            owner.PreviewSize(plan);
            owner.Report($"Ширина {width}  ×  высота {height}     Esc — отменить");
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (edge.IsEmpty) { base.OnMouseUp(e); return; }
            var plan = pending;
            edge = Point.Empty;
            pending = null;
            Capture = false;
            if (plan == null || plan[element] == RibbonFile.Bounds(element))
            {
                owner.SelectItem(element);
                owner.Report("Размер не изменён");
                return;
            }
            foreach (var (child, rect) in plan)
                if (rect != RibbonFile.Bounds(child)) RibbonFile.Place(child, rect);
            owner.item = element;
            owner.MarkChanged("Изменить размер — " + owner.HistoryLabel(element));
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (Capture || edge.IsEmpty) return;
            edge = Point.Empty;
            pending = null;
            if (owner.IsDisposed || owner.Disposing || IsDisposed || Disposing) return;
            owner.PreviewSize(null);
            owner.Report("Изменение размера отменено");
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData != Keys.Escape || edge.IsEmpty) return base.ProcessCmdKey(ref msg, keyData);
            Capture = false;
            return true;
        }
    }

    private void PreviewSize(Dictionary<XElement, Rectangle>? plan)
    {
        canvas.SuspendLayout();
        foreach (var button in canvas.Controls.OfType<ResizeButton>())
        {
            var rect = plan == null ? RibbonFile.Bounds(button.Element) : plan[button.Element];
            button.Bounds = new Rectangle(rect.X * CellWidth + 1, rect.Y * CellHeight + 1,
                rect.Width * CellWidth - 2, rect.Height * CellHeight - 2);
            button.Invalidate();
        }
        canvas.ResumeLayout();
    }

    private static Dictionary<XElement, Rectangle>? ResizeLayout(XElement selected, Rectangle proposed, int rows)
    {
        var original = RibbonFile.Bounds(selected);
        var neighbors = selected.Parent!.Elements().Where(e => e != selected && RibbonFile.IsItem(e))
            .OrderBy(e => RibbonFile.Bounds(e).Left).ThenBy(e => RibbonFile.Bounds(e).Top).ToArray();
        var plan = new Dictionary<XElement, Rectangle>();
        // Retain the order of preceding columns when the left edge reaches a neighbour.
        foreach (var child in neighbors)
        {
            var rect = RibbonFile.Bounds(child);
            if (rect.Right <= original.Left && rect.Bottom > proposed.Top && rect.Top < proposed.Bottom)
                proposed.X = Math.Max(proposed.X, rect.Right);
        }
        plan[selected] = proposed;
        if (proposed == original)
        {
            foreach (var child in neighbors) plan[child] = RibbonFile.Bounds(child);
            return plan;
        }
        var occupiedRight = neighbors.Select(RibbonFile.Bounds)
            .Where(r => r.Left < original.Right && r.Right > original.Left)
            .Select(r => r.Right).DefaultIfEmpty(0).Max();
        var shift = Math.Max(proposed.Right, occupiedRight) - Math.Max(original.Right, occupiedRight);
        foreach (var child in neighbors)
        {
            var rect = RibbonFile.Bounds(child);
            if (rect.Left >= original.Right) rect.X += shift;
            if (rect.Left == original.Left && rect.Top >= original.Bottom && proposed.Top == original.Top)
            {
                var top = rect.Y + proposed.Height - original.Height;
                if (top >= 0 && top + rect.Height <= rows) rect.Y = top;
            }
            // Move overflowing stack members and any following columns past the obstacle.
            while (true)
            {
                var right = plan.Values.Where(r => r.IntersectsWith(rect)).Select(r => r.Right).DefaultIfEmpty(rect.Left).Max();
                if (right == rect.Left) break;
                rect.X = right;
            }
            if (rect.X < 0 || rect.Right > 2000) return null;
            plan[child] = rect;
        }
        return plan;
    }
}
