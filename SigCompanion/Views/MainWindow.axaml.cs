using System;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;

namespace SigCompanion.Views
{
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();

            if (OperatingSystem.IsWindows())
            {
                WindowDrawnDecorations.SetTitleBarDecorations(this,
                    TitleBarDecorations.MinimizeButton | TitleBarDecorations.MaximizeButton | TitleBarDecorations.CloseButton);
                ExtendClientAreaToDecorationsHint = true;
            }
        }
    }
}