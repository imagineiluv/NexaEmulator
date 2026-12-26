using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using NexaEmulator.Desktop.ViewModels;
using NexaFramework.Design.Wpf;

namespace NexaEmulator.Desktop.Controls
{
    /// <summary>라이브러리의 <see cref="Icons"/>에 없는 그림. 같은 24칸 바탕에 선으로만 그린다.</summary>
    public static class EmulatorIcons
    {
        public static Geometry Bell { get; } = Parse("M6,16 V11 A6,6 0 0 1 18,11 V16 L20,18 H4 Z M10,21 H14");
        public static Geometry Branch { get; } = Parse("M4,12 H10 L15,6 H20 M10,12 L15,18 H20 M17,3 L20,6 L17,9 M17,15 L20,18 L17,21");
        public static Geometry Call { get; } = Parse("M13,4 H20 V11 M20,4 L11,13 M17,14 V20 H4 V7 H10");
        public static Geometry Checklist { get; } = Parse("M4,6 L5.5,7.5 L8.5,4.5 M12,6 H20 M4,12 L5.5,13.5 L8.5,10.5 M12,12 H20 M4,18 L5.5,19.5 L8.5,16.5 M12,18 H20");
        public static Geometry Clock { get; } = Parse("M12,3.5 A8.5,8.5 0 1 1 11.99,3.5 Z M12,7.5 V12 L15,14");
        public static Geometry Export { get; } = Parse("M12,4 V15 M7,10.5 L12,15.5 L17,10.5 M4,20 H20");
        public static Geometry Fit { get; } = Parse("M4,9 V4 H9 M15,4 H20 V9 M20,15 V20 H15 M9,20 H4 V15");
        public static Geometry Help { get; } = Parse("M12,3.5 A8.5,8.5 0 1 1 11.99,3.5 Z M9.5,9.5 A2.5,2.5 0 1 1 12,12.2 V13.5 M12,16.3 V16.4");
        public static Geometry Import { get; } = Parse("M12,16 V5 M7,9.5 L12,4.5 L17,9.5 M4,20 H20");
        public static Geometry Layout { get; } = Parse("M4,4 H10 V10 H4 Z M14,14 H20 V20 H14 Z M10,7 H17 V14");
        public static Geometry Link { get; } = Parse("M10,14 L14,10 M9,11 L6,14 A3.5,3.5 0 0 0 10,18 L13,15 M11,9 L14,6 A3.5,3.5 0 0 1 18,10 L15,13");
        public static Geometry List { get; } = Parse("M4,6 H4.1 M8,6 H20 M4,12 H4.1 M8,12 H20 M4,18 H4.1 M8,18 H20");
        public static Geometry Message { get; } = Parse("M4,5 H20 V16 H11 L7,20 V16 H4 Z");
        public static Geometry Moon { get; } = Parse("M19.5,14.5 A8,8 0 1 1 9.5,4.5 A6.5,6.5 0 0 0 19.5,14.5 Z");
        public static Geometry More { get; } = Parse("M5,11.3 A0.7,0.7 0 1 1 4.99,11.3 Z M12,11.3 A0.7,0.7 0 1 1 11.99,11.3 Z M19,11.3 A0.7,0.7 0 1 1 18.99,11.3 Z");
        public static Geometry Node { get; } = Parse("M4,8 H20 V16 H4 Z");
        public static Geometry Paste { get; } = Parse("M9,5 H5 V20 H19 V5 H15 M9,3.5 H15 V7 H9 Z");
        public static Geometry Pause { get; } = Parse("M8,5 V19 M16,5 V19");
        public static Geometry Pin { get; } = Parse("M9,4 H15 L14,11 L17,14 H7 L10,11 Z M12,14 V20");
        public static Geometry Power { get; } = Parse("M12,3.5 V11 M7,6.5 A7.5,7.5 0 1 0 17,6.5");
        public static Geometry Redo { get; } = Parse("M20,9 H9 A5,5 0 0 0 9,19 H14 M16,5 L20,9 L16,13");
        public static Geometry Rename { get; } = Parse("M4,18 L9,6 L14,18 M5.8,14 H12.2 M18,5 V19 M16,5 H20 M16,19 H20");
        public static Geometry Repeat { get; } = Parse("M4,11 V7 H20 M17,4 L20,7 L17,10 M20,13 V17 H4 M7,14 L4,17 L7,20");
        public static Geometry Shuffle { get; } = Parse("M4,7 H8 L15,17 H20 M4,17 H8 L10,14.2 M13,9.8 L15,7 H20 M17,4 L20,7 L17,10 M17,14 L20,17 L17,20");
        public static Geometry Stop { get; } = Parse("M6,6 H18 V18 H6 Z");
        public static Geometry Stopwatch { get; } = Parse("M12,6 A7.5,7.5 0 1 1 11.99,6 Z M12,9.5 V13.5 M9.5,3 H14.5 M18.5,6 L20,7.5");
        public static Geometry Sun { get; } = Parse("M12,8 A4,4 0 1 1 11.99,8 Z M12,2.5 V4.5 M12,19.5 V21.5 M2.5,12 H4.5 M19.5,12 H21.5 M5.3,5.3 L6.7,6.7 M17.3,17.3 L18.7,18.7 M18.7,5.3 L17.3,6.7 M6.7,17.3 L5.3,18.7");
        public static Geometry Tag { get; } = Parse("M4,4 H12 L20,12 L12,20 L4,12 Z M8,8 H8.1");
        public static Geometry Undo { get; } = Parse("M4,9 H15 A5,5 0 0 1 15,19 H10 M8,5 L4,9 L8,13");
        public static Geometry Variable { get; } = Parse("M9,4 C6,4 7,11 4,12 C7,13 6,20 9,20 M15,4 C18,4 17,11 20,12 C17,13 18,20 15,20");
        public static Geometry ZoomIn { get; } = Parse("M10.5,4 A6.5,6.5 0 1 1 10.49,4 Z M15.5,15.5 L20,20 M7.5,10.5 H13.5 M10.5,7.5 V13.5");
        public static Geometry ZoomOut { get; } = Parse("M10.5,4 A6.5,6.5 0 1 1 10.49,4 Z M15.5,15.5 L20,20 M7.5,10.5 H13.5");

        private static readonly Dictionary<string, Geometry> ByGlyph = new Dictionary<string, Geometry>
        {
            [IconGlyphs.Power] = Power, [IconGlyphs.Play] = Icons.Play, [IconGlyphs.Pause] = Pause, [IconGlyphs.Stop] = Stop, [IconGlyphs.Clock] = Clock,
            [IconGlyphs.Success] = Icons.Success, [IconGlyphs.Error] = Icons.Danger, [IconGlyphs.Cancel] = Icons.Danger, [IconGlyphs.Edit] = Icons.Edit,
            [IconGlyphs.Branch] = Branch, [IconGlyphs.Stopwatch] = Stopwatch, [IconGlyphs.Message] = Message, [IconGlyphs.Node] = Node, [IconGlyphs.Chip] = Node,
            [IconGlyphs.Warning] = Icons.Warning, [IconGlyphs.Copy] = Icons.Copy, [IconGlyphs.Variable] = Variable, [IconGlyphs.Shuffle] = Shuffle,
            [IconGlyphs.Repeat] = Repeat, [IconGlyphs.Call] = Call, ["\uE783"] = Icons.Danger, ["\uE946"] = Icons.Info, ["\uE73E"] = Icons.Check,
        };

        /// <summary>글자 아이콘을 쓰는 행의 그림.</summary>
        public static Geometry Of(string glyph) => ByGlyph.TryGetValue(glyph ?? string.Empty, out var shape) ? shape : Node;

        public static IValueConverter FromGlyph { get; } = new GlyphConverter();

        private static Geometry Parse(string data)
        {
            var shape = Geometry.Parse(data);
            shape.Freeze();
            return shape;
        }

        private sealed class GlyphConverter : IValueConverter
        {
            public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => Of(value as string ?? string.Empty);

            public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
        }
    }
}
