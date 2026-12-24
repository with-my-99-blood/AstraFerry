using System.Drawing;
using System.Windows.Forms;

namespace RemoteInput
{
    internal sealed partial class Launcher
    {
        private static Label Caption(string text)
        {
            return new Label { Text = text, AutoSize = true, ForeColor = Muted, Margin = new Padding(0, 2, 5, 2) };
        }

        private static Label SectionTitle(string text)
        {
            var label = Caption(text);
            label.ForeColor = Accent;
            label.Font = new Font("Microsoft YaHei UI", 10, FontStyle.Bold);
            return label;
        }

        private static TextBox TextField()
        {
            return new TextBox { BackColor = Field, ForeColor = Ink, BorderStyle = BorderStyle.FixedSingle, Dock = DockStyle.Fill };
        }

        private static TableLayoutPanel VideoRow(string caption, ComboBox choice)
        {
            var row = Grid(2, Panel);
            row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            var label = Caption(caption);
            label.Anchor = AnchorStyles.Left;
            row.Controls.Add(label, 0, 0);
            row.Controls.Add(choice, 1, 0);
            return row;
        }

        private static void ConfigureVideoChoice(ComboBox choice, string accessibleName, string[] items)
        {
            choice.DropDownStyle = ComboBoxStyle.DropDownList;
            choice.BackColor = Field;
            choice.ForeColor = Ink;
            choice.FlatStyle = FlatStyle.Flat;
            choice.Dock = DockStyle.Fill;
            choice.AccessibleName = accessibleName;
            choice.Items.AddRange(items);
            choice.SelectedIndex = 0;
        }

        private static Button ActionButton(string text, bool primary)
        {
            var button = new Button
            {
                Text = text,
                AutoSize = true,
                MinimumSize = new Size(88, 36),
                Padding = new Padding(9, 2, 9, 2),
                FlatStyle = FlatStyle.Flat,
                BackColor = primary ? Accent : Field,
                ForeColor = primary ? Background : Ink,
                UseVisualStyleBackColor = false,
            };
            button.FlatAppearance.BorderColor = primary ? Accent : Line;
            return button;
        }

        private static RadioButton ModeButton(string text)
        {
            var button = new RadioButton
            {
                Appearance = Appearance.Button,
                Text = text,
                AutoSize = true,
                TextAlign = ContentAlignment.MiddleCenter,
                Padding = new Padding(12, 2, 12, 2),
                FlatStyle = FlatStyle.Flat,
                UseVisualStyleBackColor = false,
            };
            button.FlatAppearance.BorderColor = Line;
            button.FlatAppearance.CheckedBackColor = Accent;
            return button;
        }

        private static TableLayoutPanel Grid(int columns, Color color)
        {
            return new TableLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = columns,
                BackColor = color,
                Margin = Padding.Empty,
                Dock = DockStyle.Top,
            };
        }

        private static TableLayoutPanel StackPanel(Color color, Padding padding)
        {
            var panel = Grid(1, color);
            panel.Padding = padding;
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            return panel;
        }

        private static void AddRow(TableLayoutPanel panel, Control child, int gap)
        {
            int row = panel.RowCount++;
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            child.Margin = new Padding(0, 0, 0, gap);
            panel.Controls.Add(child, 0, row);
        }

        private static FlowLayoutPanel Row(params Control[] items)
        {
            var row = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Dock = DockStyle.Top,
                WrapContents = false,
                Margin = Padding.Empty,
            };
            row.Controls.AddRange(items);
            return row;
        }

        private static FlowLayoutPanel WrappingRow(params Control[] items)
        {
            var row = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Dock = DockStyle.Top,
                WrapContents = true,
                Margin = Padding.Empty,
            };
            row.Controls.AddRange(items);
            return row;
        }

        private static TableLayoutPanel FieldRow(TextBox text, params Button[] buttons)
        {
            var row = Grid(buttons.Length + 1, Panel);
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            row.Controls.Add(text, 0, 0);
            for (int i = 0; i < buttons.Length; i++)
            {
                row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                row.Controls.Add(buttons[i], i + 1, 0);
            }
            return row;
        }
    }
}
