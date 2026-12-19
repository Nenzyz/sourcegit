using System;

namespace SourceGit.Views
{
    /// <summary>
    ///     Tower visual mode (thin hollow chevrons, solid colored folders). It follows the single-list Working Copy layout.
    /// </summary>
    public static class TowerStyle
    {
        public static bool IsOn => ViewModels.Preferences.Instance.WorkingCopyLayout == Models.WorkingCopyLayout.Single;

        public static bool PinStatusColumn => ViewModels.Preferences.Instance.PinStagingStatusColumn;

        public static void SubscribePin(Action handler) => ViewModels.Preferences.PinStagingStatusColumnChanged += handler;

        public static void UnsubscribePin(Action handler) => ViewModels.Preferences.PinStagingStatusColumnChanged -= handler;

        public static void Subscribe(Action handler) => ViewModels.Preferences.WorkingCopyLayoutChanged += handler;

        public static void Unsubscribe(Action handler) => ViewModels.Preferences.WorkingCopyLayoutChanged -= handler;
    }
}
