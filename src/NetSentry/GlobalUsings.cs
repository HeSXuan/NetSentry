// WPF and WinForms are both enabled for the tray icon. These aliases keep the
// desktop UI types unambiguous while still allowing explicit Drawing.* types.
global using Application = System.Windows.Application;
global using MessageBox = System.Windows.MessageBox;
global using Clipboard = System.Windows.Clipboard;
global using UserControl = System.Windows.Controls.UserControl;
global using Brush = System.Windows.Media.Brush;
global using Color = System.Windows.Media.Color;
global using Point = System.Windows.Point;
global using Size = System.Windows.Size;
global using Pen = System.Windows.Media.Pen;
global using Binding = System.Windows.Data.Binding;
global using ColorConverter = System.Windows.Media.ColorConverter;
global using SaveFileDialog = Microsoft.Win32.SaveFileDialog;
