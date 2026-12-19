using System;
using System.Globalization;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;

namespace SourceGit.Views
{
    public enum ChangeStatusIconMode
    {
        Unstaged,
        Staged,
        Auto,
    }

    public class ChangeStatusIcon : Control
    {
        private static readonly string[] INDICATOR = ["?", "M", "T", "+", "−", "➜", "❏", "?", "!"];
        public static readonly DirectProperty<ChangeStatusIcon, bool> IsUnstagedChangeProperty =
            AvaloniaProperty.RegisterDirect<ChangeStatusIcon, bool>(
                nameof(IsUnstagedChange),
                static o => o.IsUnstagedChange,
                static (o, v) => o.IsUnstagedChange = v);

        public bool IsUnstagedChange
        {
            get => _isUnstagedChange;
            set => SetAndRaise(IsUnstagedChangeProperty, ref _isUnstagedChange, value);
        }

        public static readonly DirectProperty<ChangeStatusIcon, ChangeStatusIconMode?> ModeProperty =
            AvaloniaProperty.RegisterDirect<ChangeStatusIcon, ChangeStatusIconMode?>(
                nameof(Mode),
                static o => o.Mode,
                static (o, v) => o.Mode = v);

        /// <summary>Which side's state the icon shows. <c>null</c> (default) follows <see cref="IsUnstagedChange"/>; Auto shows the work tree state when there is one, else the index state.</summary>
        public ChangeStatusIconMode? Mode
        {
            get => _mode;
            set => SetAndRaise(ModeProperty, ref _mode, value);
        }

        public static readonly DirectProperty<ChangeStatusIcon, Models.Change> ChangeProperty =
            AvaloniaProperty.RegisterDirect<ChangeStatusIcon, Models.Change>(
                nameof(Change),
                static o => o.Change,
                static (o, v) => o.Change = v);

        public Models.Change Change
        {
            get => _change;
            set => SetAndRaise(ChangeProperty, ref _change, value);
        }

        public override void Render(DrawingContext context)
        {
            if (_change == null || Bounds.Width <= 0)
                return;

            var typeface = new Typeface("fonts:SourceGit#JetBrains Mono NL");
            var idx = (int)StateToShow();
            var indicator = INDICATOR[idx];
            var color = ResolveColor(idx);
            var hsl = color.ToHsl();
            var color2 = ActualThemeVariant == ThemeVariant.Dark
                ? new HslColor(hsl.A, hsl.H, hsl.S, hsl.L - 0.1).ToRgb()
                : new HslColor(hsl.A, hsl.H, hsl.S, hsl.L + 0.1).ToRgb();

            var background = new LinearGradientBrush
            {
                GradientStops = [new GradientStop(color, 0), new GradientStop(color2, 1)],
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            };

            var txt = new FormattedText(
                indicator,
                CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight,
                typeface,
                Bounds.Width * 0.8,
                Brushes.White);

            var corner = (float)Math.Max(2, Bounds.Width / 16);
            var textOrigin = new Point((Bounds.Width - txt.Width) * 0.5, (Bounds.Height - txt.Height) * 0.5);
            context.DrawRectangle(background, null, new Rect(0, 0, Bounds.Width, Bounds.Height), corner, corner);
            context.DrawText(txt, textOrigin);
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            App.StatusIconColorsChanged += OnStatusIconColorsChanged;
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            App.StatusIconColorsChanged -= OnStatusIconColorsChanged;
            base.OnDetachedFromVisualTree(e);
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);

            if (change.Property == IsUnstagedChangeProperty || change.Property == ModeProperty || change.Property == ChangeProperty)
                InvalidateVisual();
            else if (change.Property.Name == nameof(ActualThemeVariant) && change.NewValue != null)
                InvalidateVisual();
        }

        private Models.ChangeState StateToShow()
        {
            return _mode switch
            {
                ChangeStatusIconMode.Unstaged => _change.WorkTree,
                ChangeStatusIconMode.Staged => _change.Index,
                ChangeStatusIconMode.Auto => _change.WorkTree != Models.ChangeState.None ? _change.WorkTree : _change.Index,
                _ => _isUnstagedChange ? _change.WorkTree : _change.Index,
            };
        }

        private Color ResolveColor(int idx)
        {
            if (idx == 0)
                return Colors.Transparent;

            return this.TryFindResource($"Color.ChangeStatus.{(Models.ChangeState)idx}", ActualThemeVariant, out var v) && v is Color c
                ? c
                : Colors.Gray;
        }

        private void OnStatusIconColorsChanged() => InvalidateVisual();

        private bool _isUnstagedChange = false;
        private ChangeStatusIconMode? _mode = null;
        private Models.Change _change = null;
    }
}
