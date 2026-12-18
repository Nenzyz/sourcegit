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

        private static CultureInfo _culture;
        private static CompareInfo _compareInfo;

        // CultureInfo.CurrentCulture is a cheap thread-static read; CompareInfo is cached and only
        // re-resolved when the culture instance actually changes (e.g. the user switches language).
        private static CompareInfo GetCompareInfo()
        {
            var culture = CultureInfo.CurrentCulture;
            if (!ReferenceEquals(culture, _culture))
            {
                _compareInfo = culture.CompareInfo;
                _culture = culture;
            }

            return _compareInfo;
        }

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

        // Culture-aware comparison first; an ordinal comparison only breaks a tie, so the result is a total order.
        private static int CompareName(ReadOnlySpan<char> l, ReadOnlySpan<char> r)
        {
            var cmp = _nativeNumeric ? GetCompareInfo().Compare(l, r, FinderOptions) : NumericSort.Compare(l, r);
            return cmp != 0 ? cmp : l.SequenceCompareTo(r);
        }

        public static int CompareNames(string l, string r)
        {
            return CompareName(l, r);
        }

        /// <summary>
        ///     Compares two repository-relative paths ('/' separated, as git reports them) component by component,
        ///     without allocating. Siblings that only differ by case or leading zeros are tie-broken at their own level,
        ///     so a flat list sorted with this comparer is exactly the depth-first order of the Finder-style tree.
        /// </summary>
        public static int ComparePaths(string l, string r)
        {
            var ls = l.AsSpan();
            var rs = r.AsSpan();
            while (true)
            {
                if (ls.IsEmpty || rs.IsEmpty)
                    break;

                var li = ls.IndexOf('/');
                var ri = rs.IndexOf('/');
                var lc = li < 0 ? ls : ls[..li];
                var rc = ri < 0 ? rs : rs[..ri];

                var cmp = CompareName(lc, rc);
                if (cmp != 0)
                    return cmp;

                if (li < 0 || ri < 0)
                {
                    // a path that ends here is shorter: it sorts first
                    if (li < 0 && ri < 0)
                        return 0;
                    return li < 0 ? -1 : 1;
                }

                ls = ls[(li + 1)..];
                rs = rs[(ri + 1)..];
            }

            return ls.Length - rs.Length;
        }

        // Shared entry points used by the views/view-models.

        public static int CompareChangePaths(string l, string r)
        {
            return FinderStyle ? ComparePaths(l, r) : NumericSort.Compare(l, r);
        }

        /// <summary>
        ///     Orders siblings of a tree. Finder mode compares the entries' real paths (not display names, which
        ///     may be compacted like "a / b"), with the same rule as <see cref="ComparePaths"/>.
        /// </summary>
        public static int CompareTreeEntries(string lPath, string lName, bool lIsFolder, string rPath, string rName, bool rIsFolder)
        {
            if (FinderStyle)
                return ComparePaths(lPath, rPath);

            if (lIsFolder == rIsFolder)
                return NumericSort.Compare(lName, rName);
            return lIsFolder ? -1 : 1;
        }
    }
}
