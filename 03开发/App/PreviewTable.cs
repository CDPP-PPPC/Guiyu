using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace Harbor;
public sealed class PreviewTable : DataGrid
{
    public PreviewTable()
    {
        AutoGenerateColumns = false; IsReadOnly = true; CanUserAddRows = false; CanUserDeleteRows = false;
        CanUserResizeColumns = true; CanUserResizeRows = false;
        SelectionMode = DataGridSelectionMode.Extended; SelectionUnit = DataGridSelectionUnit.FullRow;
        HeadersVisibility = DataGridHeadersVisibility.Column; RowHeight = 44;
        GridLinesVisibility = DataGridGridLinesVisibility.Horizontal;
        HorizontalGridLinesBrush = new SolidColorBrush(Color.FromRgb(0xE5, 0xE7, 0xEB));
        Background = Brushes.White; RowBackground = Brushes.White;
        EnableRowVirtualization = true; EnableColumnVirtualization = true;
        FontFamily = new FontFamily("Segoe UI, Microsoft YaHei"); FontSize = 13;
        Resources[SystemColors.HighlightBrushKey] = new SolidColorBrush(Color.FromRgb(0xE0, 0xF5, 0xF7));
        Resources[SystemColors.InactiveSelectionHighlightBrushKey] = new SolidColorBrush(Color.FromRgb(0xE0, 0xF5, 0xF7));
        Resources[SystemColors.HighlightTextBrushKey] = new SolidColorBrush(Color.FromRgb(0x1F, 0x29, 0x37));
        Columns.Add(LabelColumn());
        Columns.Add(TextColumn("文件名", nameof(Plan.Name), 200));
        Columns.Add(TextColumn("原因", nameof(Plan.Reason), 260));
        Columns.Add(TextColumn("原目录", nameof(Plan.Folder), 220));
        Columns.Add(TextColumn("目标目录", nameof(Plan.Destination), 220));
    }
    public void SetSelection(IEnumerable<Plan> rows)
    {
        BeginUpdateSelectedItems();
        try {SelectedItems.Clear();foreach(var row in rows)SelectedItems.Add(row);}
        finally {EndUpdateSelectedItems();}
    }
    private static DataGridTextColumn TextColumn(string header, string path, double width)
    {
        var s = new Style(typeof(TextBlock));
        s.Setters.Add(new Setter(TextBlock.MarginProperty, new Thickness(10,0,6,0))); s.Setters.Add(new Setter(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center));
        s.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis));
        s.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, new Binding(path)));
        return new DataGridTextColumn { Header = header, Width = new DataGridLength(width,DataGridLengthUnitType.Star), MinWidth=105, Binding = new Binding(path==nameof(Plan.Folder)?nameof(Plan.ShortFolder):path==nameof(Plan.Destination)?nameof(Plan.ShortTarget):path), ElementStyle = s };
    }
    private static DataGridTextColumn LabelColumn()
    {
        var s = new Style(typeof(TextBlock));
        s.Setters.Add(new Setter(TextBlock.MarginProperty, new Thickness(10,0,6,0))); s.Setters.Add(new Setter(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center));
        s.Setters.Add(new Setter(TextBlock.FontWeightProperty, FontWeights.SemiBold));
        s.Setters.Add(new Setter(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(0x6B, 0x72, 0x80))));
        Add(s, "Ready", 0x04, 0x78, 0x63); Add(s, "Conflict", 0xB6, 0x50, 0x05);
        Add(s, "Keep", 0x6B, 0x72, 0x80); Add(s, "Skip", 0xDC, 0x26, 0x26);
        return new DataGridTextColumn { Header = "结果", Width = 88, Binding = new Binding(nameof(Plan.Label)), ElementStyle = s };
    }
    private static void Add(Style s, string status, byte r, byte g, byte b)
    {
        var t = new DataTrigger { Binding = new Binding(nameof(Plan.Status)), Value = status };
        t.Setters.Add(new Setter(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(r, g, b))));
        s.Triggers.Add(t);
    }
}


