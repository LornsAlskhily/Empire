using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace EmpireGame
{
    /// <summary>
    /// The title card shown once when the game is launched, before the Start Game dialog:
    /// the name over a stretch of the game board (TitleBoard). It fades in, holds, and
    /// fades out on its own after ShowFor; a click or a key skips it. Shown only at launch
    /// (App.OnStartup), never for New Game, and never for the developer switches.
    /// </summary>
    public partial class SplashWindow : Window
    {
        public static readonly TimeSpan ShowFor = TimeSpan.FromSeconds(2.6);
        private static readonly TimeSpan Fade = TimeSpan.FromMilliseconds(350);

        private readonly DispatcherTimer timer;
        private bool leaving;

        public SplashWindow()
        {
            InitializeComponent();
            BoardBrush.ImageSource = TitleBoard.Picture;

            timer = new DispatcherTimer { Interval = ShowFor };
            timer.Tick += (_, _) => Leave();

            Loaded += (_, _) =>
            {
                BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Fade));
                var grow = new DoubleAnimation(0.94, 1, TimeSpan.FromMilliseconds(900)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
                TitleScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, grow);
                TitleScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, grow);
                timer.Start();
            };
            MouseLeftButtonDown += (_, _) => Leave();
            KeyDown += (_, _) => Leave();
        }

        private void Leave()
        {
            if (leaving) return;
            leaving = true;
            timer.Stop();
            var fade = new DoubleAnimation(Opacity, 0, Fade);
            fade.Completed += (_, _) => Close();
            BeginAnimation(OpacityProperty, fade);
        }

        /// <summary>Developer aid for the render-preview switch: fully shown, not animating.</summary>
        internal void ShowStill()
        {
            timer.Stop();
            Opacity = 1;
        }
    }
}
