using System.Windows;
using System.Windows.Media;
using System.Windows.Shapes;

namespace SinaisDoPC.App
{
    /// <summary>
    /// Ícones originais em SVG (dados de caminho, caixa de 24×24, traço de 1,8), desenhados para este
    /// aplicativo. Nenhuma biblioteca de ícones, emoji ou imagem externa é usada.
    /// </summary>
    public static class Icons
    {
        public const string Overview = "M4 4h6.5v6.5H4z M13.5 4H20v6.5h-6.5z M4 13.5h6.5V20H4z M13.5 13.5H20V20h-6.5z";
        public const string Pulse = "M2.5 12h4l2.2-6 4.6 12 2.6-7.2 1.4 1.2h4.2";
        public const string Storage = "M4 6.5c0-1.7 3.6-3 8-3s8 1.3 8 3-3.6 3-8 3-8-1.3-8-3z M4 6.5v11c0 1.7 3.6 3 8 3s8-1.3 8-3v-11 M4 12c0 1.7 3.6 3 8 3s8-1.3 8-3";
        public const string History = "M3.5 12a8.5 8.5 0 1 0 2.5-6 M3.5 4.5V8h3.5 M12 7.5V12l3 2";
        public const string Shield = "M12 3l7.5 3v5.5c0 4.6-3.2 8.2-7.5 9.5-4.3-1.3-7.5-4.9-7.5-9.5V6z M8.6 12.2l2.3 2.3 4.6-4.8";
        public const string Cloud = "M7.5 18.5h9.8a4 4 0 0 0 .6-8 5.8 5.8 0 0 0-11.2 1.4A3.4 3.4 0 0 0 7.5 18.5z";
        public const string Sliders = "M4 7h9 M17 7h3 M4 17h3 M11 17h9 M15 4.8v4.4 M9 14.8v4.4 M4 12h5 M13 12h7 M11 9.8v4.4";
        public const string Chat = "M5 5.5h14a1.5 1.5 0 0 1 1.5 1.5v8.5A1.5 1.5 0 0 1 19 17h-8l-4.5 3.5V17H5a1.5 1.5 0 0 1-1.5-1.5V7A1.5 1.5 0 0 1 5 5.5z M8.5 11.2h.1 M12 11.2h.1 M15.5 11.2h.1";
        public const string Spark = "M12 3.5l1.9 5.1 5.1 1.9-5.1 1.9L12 17.5l-1.9-5.1L5 10.5l5.1-1.9z M18.5 15.5l.8 2.2 2.2.8-2.2.8-.8 2.2-.8-2.2-2.2-.8 2.2-.8z";
        public const string Cpu = "M7 7h10v10H7z M10 10h4v4h-4z M9.5 3.5V7 M14.5 3.5V7 M9.5 17v3.5 M14.5 17v3.5 M3.5 9.5H7 M3.5 14.5H7 M17 9.5h3.5 M17 14.5h3.5";
        public const string Memory = "M3.5 8h17v8.5h-17z M7 8v8.5 M11 8v8.5 M15 8v8.5 M5.5 16.5v3 M18.5 16.5v3 M9 19.5h6";
        public const string Gpu = "M3 6.5h16.5v10H3z M3 19.5V6.5 M19.5 9.5h1.5v4h-1.5 M11 11.5m-3 0a3 3 0 1 0 6 0a3 3 0 1 0-6 0 M6 16.5v3 M9 16.5v3";
        public const string Disk = "M4 14.5V6.5A2 2 0 0 1 6 4.5h12a2 2 0 0 1 2 2v8 M4 14.5h16v3a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2z M16.5 17h.1 M13.5 17h.1";
        public const string List = "M8.5 6.5h11 M8.5 12h11 M8.5 17.5h11 M4.5 6.5h.1 M4.5 12h.1 M4.5 17.5h.1";
        public const string Clock = "M12 3.5a8.5 8.5 0 1 0 0 17 8.5 8.5 0 0 0 0-17z M12 7.5V12l3 1.8";
        public const string Folder = "M3.5 7.5a2 2 0 0 1 2-2h4l2 2h7a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2h-13a2 2 0 0 1-2-2z";
        public const string FileI = "M6.5 3.5h7l4 4v13h-11z M13.5 3.5v4h4";
        public const string External = "M13.5 4.5h6v6 M19.5 4.5l-8 8 M17.5 14v4.5a1 1 0 0 1-1 1h-11a1 1 0 0 1-1-1v-11a1 1 0 0 1 1-1H10";
        public const string Close = "M6 6l12 12 M18 6L6 18";
        public const string ChevronRight = "M9.5 5.5l6.5 6.5-6.5 6.5";
        public const string ChevronLeft = "M14.5 5.5L8 12l6.5 6.5";
        public const string Refresh = "M19.5 12a7.5 7.5 0 1 1-2.2-5.3 M19.5 4.5v4h-4";
        public const string Play = "M8 5.5v13l10.5-6.5z";
        public const string Stop = "M7 7h10v10H7z";
        public const string Search = "M10.5 4.5a6 6 0 1 0 0 12 6 6 0 0 0 0-12z M15 15l4.5 4.5";
        public const string Warning = "M12 4l9 15.5H3z M12 10v4.2 M12 17h.1";
        public const string Check = "M5 12.5l4.5 4.5L19 7.5";
        public const string Lock = "M6 10.5h12v9.5H6z M8.5 10.5V8a3.5 3.5 0 0 1 7 0v2.5 M12 14.5v2";
        public const string Info = "M12 3.5a8.5 8.5 0 1 0 0 17 8.5 8.5 0 0 0 0-17z M12 11v5.5 M12 7.8h.1";
        public const string Copy = "M8.5 8.5h11v11h-11z M15.5 8.5v-4h-11v11h4";
        public const string Link = "M10 14a4 4 0 0 0 5.7 0l3-3a4 4 0 0 0-5.7-5.7l-1 1 M14 10a4 4 0 0 0-5.7 0l-3 3a4 4 0 0 0 5.7 5.7l1-1";
        public const string ArrowUp = "M12 19V5 M6 11l6-6 6 6";
        public const string ArrowDown = "M12 5v14 M6 13l6 6 6-6";
        public const string Tree = "M3.5 3.5h9v9h-9z M14.5 3.5h6v5h-6z M14.5 10.5h6v10h-6z M3.5 14.5h9v6h-9z";
        public const string Layers = "M12 3.5l8.5 4.5L12 12.5 3.5 8z M3.5 12l8.5 4.5 8.5-4.5 M3.5 16l8.5 4.5 8.5-4.5";
        public const string Duplicate = "M8 8h11.5v11.5H8z M4.5 15.5V4.5h11 M11.5 13.8h4.5 M13.8 11.5V16";
        public const string Robot = "M6.5 8.5h11a2 2 0 0 1 2 2v7a2 2 0 0 1-2 2h-11a2 2 0 0 1-2-2v-7a2 2 0 0 1 2-2z M12 8.5V5 M12 4.5h.1 M9 13.5h.1 M15 13.5h.1 M9.5 16.5h5";
        public const string Upload = "M12 15.5V4.5 M7.5 9L12 4.5 16.5 9 M4.5 15v3.5a1.5 1.5 0 0 0 1.5 1.5h12a1.5 1.5 0 0 0 1.5-1.5V15";
        public const string Restore = "M4.5 12a7.5 7.5 0 1 0 2.2-5.3 M4.5 4.5v4h4 M12 8.5V12l2.5 1.5";
        public const string Power = "M12 3.5v8 M7 6.2a7.5 7.5 0 1 0 10 0";
        public const string Window = "M4 5h16v14H4z M4 9h16";
        public const string Plus = "M12 5v14 M5 12h14";
        public const string Minus = "M5 12h14";
        public const string Eye = "M2.5 12s3.5-6.5 9.5-6.5 9.5 6.5 9.5 6.5-3.5 6.5-9.5 6.5S2.5 12 2.5 12z M12 9.2a2.8 2.8 0 1 0 0 5.6 2.8 2.8 0 0 0 0-5.6z";
        public const string Gamepad = "M7 8.5h10a4 4 0 0 1 4 4v1a3 3 0 0 1-5.3 1.9L14.5 14h-5l-1.2 1.4A3 3 0 0 1 3 13.5v-1a4 4 0 0 1 4-4z M7.5 11v3 M6 12.5h3 M15.5 12h.1 M17.5 13.5h.1";
        public const string Code = "M8.5 7.5L4 12l4.5 4.5 M15.5 7.5L20 12l-4.5 4.5 M13.5 5l-3 14";
        public const string Box = "M12 3.5l8 4.2v8.6l-8 4.2-8-4.2V7.7z M4 7.7l8 4.3 8-4.3 M12 12v8.5";

        /// <summary>Desenha o ícone numa caixa de 24×24 escalada para o tamanho pedido.</summary>
        public static FrameworkElement Make(string data, Brush stroke, double size = 18, double thickness = 1.8)
        {
            var p = new Path
            {
                Data = Geometry.Parse(data),
                Stroke = stroke,
                StrokeThickness = thickness,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
            };
            var canvas = new System.Windows.Controls.Canvas { Width = 24, Height = 24 };
            canvas.Children.Add(p);
            return new System.Windows.Controls.Viewbox { Width = size, Height = size, Child = canvas, Stretch = Stretch.Uniform, IsHitTestVisible = false };
        }

        public static Path PathOf(FrameworkElement icon) => (Path)((System.Windows.Controls.Canvas)((System.Windows.Controls.Viewbox)icon).Child).Children[0];
    }
}