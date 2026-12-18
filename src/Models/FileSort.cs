using System;
using System.Globalization;

namespace SourceGit.Models
{
    /// <summary>
    ///     Single place that decides how files and folders are ordered for display.
    ///     OFF (default): the historical behavior (folders first, <see cref="NumericSort"/>).
    ///     ON: macOS Finder-like order - one combined list (folders are not grouped), natural numeric runs,
    ///     case-insensitive, culture-aware; ties are broken ordinally so the order is stable.
    /// </summary>
    public static class FileSort
    {
        public static bool FinderStyle { get; set; } = false;

        // CompareOptions.NumericOrdering (.NET 10) is implemented by ICU only. The app does not enable
        // InvariantGlobalization, but ICU may be missing/limited on a given machine; probe once and fall back
        // to the hand-written natural comparer, which is already numeric and case-insensitive.
        private const CompareOptions FinderOptions = CompareOptions.IgnoreCase | CompareOptions.NumericOrdering;

        private static readonly bool _nativeNumeric = ProbeNativeNumeric();

        private static bool ProbeNativeNumeric()
        {
            try
            {
                var info = CultureInfo.CurrentCulture.CompareInfo;
                return info.Compare("a2", "a10", FinderOptions) < 0 && info.Compare("A", "a", FinderOptions) == 0;
            }
            catch
            {
                return false;
            }
        }

        public static int CompareNames(string l, string r)
        {
            int cmp;
            if (_nativeNumeric)
                cmp = CultureInfo.CurrentCulture.CompareInfo.Compare(l, r, FinderOptions);
            else
                cmp = NumericSort.Compare(l, r);

            return cmp != 0 ? cmp : string.CompareOrdinal(l, r);
        }

        /// <summary>
        ///     Compares two repository-relative paths component by component, so the result matches the
        ///     depth-first order of the Finder-style tree.
        /// </summary>
        public static int ComparePaths(string l, string r)
        {
            var ls = l.Split(['/', '\\']);
            var rs = r.Split(['/', '\\']);
            var min = Math.Min(ls.Length, rs.Length);
            var tie = 0;
            for (var i = 0; i < min; i++)
            {
                var cmp = CompareComponents(ls[i], rs[i], out var ordinal);
                if (cmp != 0)
                    return cmp;
                if (tie == 0)
                    tie = ordinal;
            }

            if (ls.Length != rs.Length)
                return ls.Length - rs.Length;

            // "a/b" and "a\b" are the same location; only genuinely different spellings are tie-broken.
            return tie;
        }

        private static int CompareComponents(string l, string r, out int ordinalTie)
        {
            ordinalTie = 0;
            int cmp = _nativeNumeric
                ? CultureInfo.CurrentCulture.CompareInfo.Compare(l, r, FinderOptions)
                : NumericSort.Compare(l, r);
            if (cmp == 0)
                ordinalTie = string.CompareOrdinal(l, r);
            return cmp;
        }

        // Shared entry points used by the views/view-models.

        public static int CompareChangePaths(string l, string r)
        {
            return FinderStyle ? ComparePaths(l, r) : NumericSort.Compare(l, r);
        }

        public static int CompareTreeEntries(string lName, bool lIsFolder, string rName, bool rIsFolder)
        {
            if (FinderStyle)
                return CompareNames(lName, rName);

            if (lIsFolder == rIsFolder)
                return NumericSort.Compare(lName, rName);
            return lIsFolder ? -1 : 1;
        }
    }
}
