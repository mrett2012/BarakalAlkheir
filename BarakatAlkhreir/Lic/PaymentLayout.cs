using System;
using System.Drawing;
using System.Windows.Forms;
using Telerik.WinControls.UI;

namespace BarakalAlkheir.Lic
{
    // Layout shared only by the receipt screens. Columns are specified from right to left.
    internal static class PaymentLayout
    {
        internal static readonly Color Teal = Color.FromArgb(0, 103, 96);
        internal static readonly Color Mint = Color.FromArgb(219, 246, 239);
        internal static readonly Color Ink = Color.FromArgb(22, 39, 59);
        internal static readonly Color Pale = Color.FromArgb(243, 247, 250);
        internal static readonly Color Border = Color.FromArgb(205, 216, 226);
        internal static readonly Color Danger = Color.FromArgb(166, 43, 48);
        internal static readonly Font Body = new Font("Segoe UI", 11);
        internal static readonly Font Bold = new Font("Segoe UI", 11, FontStyle.Bold);
        internal static readonly Font Heading = new Font("Segoe UI", 14, FontStyle.Bold);

        internal static TableLayoutPanel Rows(params int[] heights)
        {
            var panel = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 1,
                RowCount = heights.Length, RightToLeft = RightToLeft.No };
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (var height in heights)
                panel.RowStyles.Add(height == 0 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.Absolute, height));
            return panel;
        }

        // Positive widths are fixed, negative widths are proportional shares.
        internal static TableLayoutPanel Line(params int[] widths)
        {
            var panel = new TableLayoutPanel { Dock = DockStyle.Fill, Margin = Padding.Empty,
                RightToLeft = RightToLeft.Yes, ColumnCount = widths.Length, RowCount = 1 };
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            foreach (var width in widths)
                panel.ColumnStyles.Add(width < 0 ? new ColumnStyle(SizeType.Percent, -width) : new ColumnStyle(SizeType.Absolute, width));
            return panel;
        }

        internal static Label Caption(string text, Font font = null)
        {
            return new Label { Text = text, Dock = DockStyle.Fill, Font = font ?? Body, ForeColor = Ink,
                RightToLeft = RightToLeft.Yes, TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false, AutoEllipsis = true, Margin = new Padding(6, 0, 6, 0) };
        }

        internal static Button Action(string text, EventHandler onClick, bool primary = false)
        {
            var button = new Button { Text = text, Font = Bold, Dock = DockStyle.Fill, Cursor = Cursors.Hand,
                BackColor = primary ? Teal : Color.White, ForeColor = primary ? Color.White : Ink,
                FlatStyle = FlatStyle.Flat, Margin = new Padding(4, 5, 4, 5), RightToLeft = RightToLeft.Yes };
            button.FlatAppearance.BorderColor = primary ? Teal : Border;
            button.Click += onClick;
            return button;
        }

        internal static TableLayoutPanel Field(string title, Control value)
        {
            var panel = Rows(27, 0);
            panel.Controls.Add(Caption(title), 0, 0);
            panel.Controls.Add(value, 0, 1);
            value.AccessibleName = title;
            return panel;
        }

        internal static RadGridView Grid()
        {
            var grid = new RadGridView { Dock = DockStyle.Fill, Margin = Padding.Empty, Font = Body,
                RightToLeft = RightToLeft.Yes, ReadOnly = true, AllowAddNewRow = false,
                AllowDeleteRow = false, AllowColumnReorder = false, ShowGroupPanel = false,
                ShowRowHeaderColumn = false, AutoGenerateColumns = false, EnableGrouping = false,
                EnableSorting = false, AutoSizeColumnsMode = GridViewAutoSizeColumnsMode.Fill };
            grid.TableElement.RowHeight = 39;
            grid.TableElement.TableHeaderHeight = 41;
            grid.TableElement.BackColor = Color.White;
            grid.ViewCellFormatting += (s, e) =>
            {
                if (!(e.CellElement is GridHeaderCellElement)) return;
                e.CellElement.Font = Bold;
                e.CellElement.ForeColor = Ink;
                e.CellElement.DrawFill = true;
                e.CellElement.GradientStyle = Telerik.WinControls.GradientStyles.Solid;
                e.CellElement.BackColor = Color.FromArgb(230, 238, 244);
            };
            return grid;
        }

        internal static void Column(RadGridView grid, string key, string title, int width)
        {
            grid.Columns.Add(new GridViewTextBoxColumn(key) { HeaderText = title, Width = width,
                TextAlignment = ContentAlignment.MiddleCenter, HeaderTextAlignment = ContentAlignment.MiddleCenter });
        }
    }
}
