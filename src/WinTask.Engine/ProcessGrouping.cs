using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using WinTask.Domain;

namespace WinTask.Engine;

public static partial class ProcessViewLogic
{
    /// <summary>
    /// Immutable per-snapshot application grouping model. Built once per snapshot/grouping mode and
    /// reused by search, sort, fold, partition and language projections.
    /// Internal group keys (pkg:/aumid:/exe:/proc:) never enter display fields.
    /// </summary>
    public sealed class ProcessGroupingModel
    {
        private readonly TreeGroupingModel _data;
        private readonly Dictionary<ProcessKey, string> _rowKeys;
        private readonly Dictionary<ProcessKey, int> _rowIndices;
        private readonly ProcessRowView[] _rows;

        internal ProcessGroupingModel(
            TreeGroupingModel data,
            ProcessRowView[] rows,
            Dictionary<ProcessKey, string> rowKeys,
            Dictionary<ProcessKey, int> rowIndices)
        {
            _data = data;
            _rows = rows;
            _rowKeys = rowKeys;
            _rowIndices = rowIndices;
        }

        public int RowCount => _rows.Length;

        public int GroupCount => _data.Groups.Count;

        public int SingleCount => _data.Singles.Count;

        internal TreeGroupingModel Data => _data;

        public IReadOnlyList<ProcessRowView> Rows => _rows;

        /// <summary>
        /// Reuses the grouping structure for a newer snapshot when every row keeps the same
        /// identity/tree/label inputs, refreshing only the row views read for live metrics.
        /// The caller must be the model owner (UI thread); returns false when the structure must
        /// be rebuilt because process membership, identity, tree edges or display summaries changed.
        /// </summary>
        public bool TryRebase(IReadOnlyList<ProcessRowView> rows)
        {
            ArgumentNullException.ThrowIfNull(rows);
            int count = rows.Count;
            if (count != _rows.Length)
            {
                return false;
            }

            for (int i = 0; i < count; i++)
            {
                if (!SameGroupingIdentity(_rows[i], rows[i]))
                {
                    return false;
                }
            }

            for (int i = 0; i < count; i++)
            {
                _rows[i] = rows[i];
            }

            for (int g = 0; g < _data.Groups.Count; g++)
            {
                TreeGroup group = _data.Groups[g];
                group.Root = _rows[_rowIndices[group.Root.Key]];
                if (group.Primary.IsValid)
                {
                    group.Primary = _rows[_rowIndices[group.Primary.Key]];
                }

                List<TreeMember> members = group.Members;
                for (int m = 0; m < members.Count; m++)
                {
                    TreeMember member = members[m];
                    members[m] = member with { Row = _rows[member.Index] };
                }
            }

            List<SingleRowInfo> singles = _data.Singles;
            for (int s = 0; s < singles.Count; s++)
            {
                SingleRowInfo single = singles[s];
                singles[s] = single with { Row = _rows[single.Index] };
            }

            return true;
        }

        private static bool SameGroupingIdentity(ProcessRowView left, ProcessRowView right) =>
            left.Key.Equals(right.Key)
            && left.ParentPid == right.ParentPid
            && left.SessionId == right.SessionId
            && left.HasVisibleWindow == right.HasVisibleWindow
            && left.IsCritical == right.IsCritical
            && left.IdentitySource == right.IdentitySource
            && string.Equals(left.Name, right.Name, StringComparison.Ordinal)
            && string.Equals(left.Path, right.Path, StringComparison.Ordinal)
            && string.Equals(left.DisplayName, right.DisplayName, StringComparison.Ordinal)
            && string.Equals(left.ApplicationName, right.ApplicationName, StringComparison.Ordinal)
            && string.Equals(left.PackageGroupKey, right.PackageGroupKey, StringComparison.Ordinal)
            && string.Equals(left.GroupKey, right.GroupKey, StringComparison.Ordinal);

        public bool TryGetRowGroupKey(ProcessKey key, out string groupKey) =>
            _rowKeys.TryGetValue(key, out groupKey!);

        public ProcessGroupMembership? FindMembership(ProcessKey key)
        {
            if (!_data.Membership.TryGetValue(key, out (TreeGroup Group, ProcessGroupReason Reason) info))
            {
                return null;
            }

            string title = ResolveMembershipTitle(info.Group);
            return new ProcessGroupMembership(info.Group.Key, info.Reason, info.Group.Root.Pid)
            {
                GroupTitle = title,
            };
        }

        public IReadOnlyList<ProcessGroupMember> GetMembers(string groupKey)
        {
            var result = new List<ProcessGroupMember>();
            if (string.IsNullOrEmpty(groupKey))
            {
                return result;
            }

            for (int g = 0; g < _data.Groups.Count; g++)
            {
                TreeGroup group = _data.Groups[g];
                if (!string.Equals(group.Key, groupKey, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                for (int m = 0; m < group.Members.Count; m++)
                {
                    TreeMember member = group.Members[m];
                    result.Add(new ProcessGroupMember(member.Row, member.Reason));
                }

                break;
            }

            return result;
        }

        private static string ResolveMembershipTitle(TreeGroup group)
        {
            (string displayName, _) = ResolveTreeGroupIdentity(group, group.Members);
            if (string.IsNullOrWhiteSpace(displayName) || Grouping.IsInternalKey(displayName))
            {
                return FallbackGroupTitle(group.Root, string.Empty);
            }

            return displayName;
        }
    }

    public static ProcessGroupingModel BuildGroupingModel(IReadOnlyList<ProcessRowView> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return BuildUnifiedGroupingModel(rows);
    }

    public static ProcessGroupingModel BuildGroupingModel(IReadOnlyList<ProcessRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return BuildUnifiedGroupingModel(Wrap(rows));
    }

    private static ProcessGroupingModel BuildUnifiedGroupingModel(IReadOnlyList<ProcessRowView> sourceRows)
    {
        int count = sourceRows.Count;
        var rows = new ProcessRowView[count];
        var data = new TreeGroupingModel();
        var rowKeys = new Dictionary<ProcessKey, string>(count);
        var rowIndices = new Dictionary<ProcessKey, int>(count);
        var byPid = new Dictionary<uint, int>(count);
        for (int i = 0; i < count; i++)
        {
            ProcessRowView row = sourceRows[i];
            rows[i] = row;
            rowIndices[row.Key] = i;
            byPid[row.Pid] = i;
        }

        var identityKeys = new string?[count];
        var sources = new ProcessIdentitySource[count];
        var isSystemHost = new bool[count];
        var isStrong = new bool[count];
        var consumed = new bool[count];
        var parent = new int[count];
        Array.Fill(parent, -1);
        var children = new List<int>?[count];

        for (int i = 0; i < count; i++)
        {
            ProcessRowView row = rows[i];
            isSystemHost[i] = Grouping.IsSystemHostProcess(row.Name, row.Path);
            string? key = null;
            ProcessIdentitySource source = row.IdentitySource;
            if (source == ProcessIdentitySource.WorkUnitOwner
                && !string.IsNullOrEmpty(row.GroupKey))
            {
                key = row.GroupKey;
            }
            else if (!string.IsNullOrEmpty(row.PackageGroupKey))
            {
                key = row.PackageGroupKey;
                if (source == ProcessIdentitySource.None)
                {
                    source = Grouping.IdentitySourceForPackageKey(key!);
                }
            }
            else if (!string.IsNullOrEmpty(row.GroupKey))
            {
                key = row.GroupKey;
                if (source == ProcessIdentitySource.None)
                {
                    source = Grouping.IsPackageKey(key)
                        ? Grouping.IdentitySourceForPackageKey(key!)
                        : ProcessIdentitySource.ExecutablePath;
                }
            }
            else if (!string.IsNullOrWhiteSpace(row.Path))
            {
                key = Grouping.PathKeyFor(row.Path!, row.SessionId);
                if (source == ProcessIdentitySource.None)
                {
                    source = ProcessIdentitySource.ExecutablePath;
                }
            }

            identityKeys[i] = key;
            sources[i] = source;
            isStrong[i] = !isSystemHost[i]
                && key is not null
                && source is ProcessIdentitySource.PackageIdentity
                    or ProcessIdentitySource.AppUserModelId
                    or ProcessIdentitySource.WorkUnitOwner;
        }

        // Validated tree edges: self/cycle guards, creation-time order, Explorer/system-host boundaries,
        // and strong-identity isolation (only WorkUnit/AUMID/non-strong trees may follow an owner tree;
        // packaged children outside the package directory stay isolated).
        for (int i = 0; i < count; i++)
        {
            ProcessRowView row = rows[i];
            if (isSystemHost[i] || isStrong[i] || IsShellBoundaryRoot(row)
                || row.ParentPid == 0 || row.ParentPid == row.Pid
                || !byPid.TryGetValue(row.ParentPid, out int parentIndex)
                || isSystemHost[parentIndex]
                || IsShellBoundaryRoot(rows[parentIndex])
                || !ProcessTopology.IsValidParentLink(rows[parentIndex], row))
            {
                continue;
            }

            if (isStrong[parentIndex]
                && sources[parentIndex] == ProcessIdentitySource.PackageIdentity
                && !IsInsidePackageDirectory(rows[parentIndex].Path, row.Path))
            {
                continue;
            }

            parent[i] = parentIndex;
            (children[parentIndex] ??= []).Add(i);
        }

        void AddMember(TreeGroup group, int index, ProcessGroupReason reason, int depth)
        {
            if (consumed[index])
            {
                return;
            }

            consumed[index] = true;
            ProcessRowView row = rows[index];
            group.Members.Add(new TreeMember(row, reason, index, depth));
            if (row.HasVisibleWindow)
            {
                group.IsWindowApp = true;
            }

            if (index < group.FirstIndex)
            {
                group.FirstIndex = index;
            }

            data.Membership[row.Key] = (group, reason);
        }

        void TraverseChildren(TreeGroup group, int parentIndex, int depth)
        {
            List<int>? list = children[parentIndex];
            if (list is null)
            {
                return;
            }

            for (int c = 0; c < list.Count; c++)
            {
                int childIndex = list[c];
                if (consumed[childIndex] || isSystemHost[childIndex] || isStrong[childIndex])
                {
                    continue;
                }

                string? parentKey = identityKeys[parentIndex];
                string? childKey = identityKeys[childIndex];
                ProcessGroupReason reason = parentKey is not null
                    && childKey is not null
                    && string.Equals(parentKey, childKey, StringComparison.OrdinalIgnoreCase)
                        ? ProcessGroupReason.SameExecutable
                        : ProcessGroupReason.ChildProcess;
                AddMember(group, childIndex, reason, depth + 1);
                TraverseChildren(group, childIndex, depth + 1);
            }
        }

        // 1. Strong identity buckets: package/AUMID/WorkUnit host keys, including fallback owner rows
        //    sharing the same resolved key. Root selection is deterministic independent of row order.
        var strongKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < count; i++)
        {
            if (isStrong[i])
            {
                strongKeys.Add(identityKeys[i]!);
            }
        }

        var strongBuckets = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        if (strongKeys.Count > 0)
        {
            for (int i = 0; i < count; i++)
            {
                string? key = identityKeys[i];
                if (!isSystemHost[i] && key is not null && strongKeys.Contains(key))
                {
                    if (!strongBuckets.TryGetValue(key, out List<int>? bucket))
                    {
                        bucket = [];
                        strongBuckets.Add(key, bucket);
                    }

                    bucket.Add(i);
                }
            }
        }

        var strongKeysOrdered = new List<string>(strongBuckets.Keys);
        strongKeysOrdered.Sort(StringComparer.OrdinalIgnoreCase);
        for (int k = 0; k < strongKeysOrdered.Count; k++)
        {
            string key = strongKeysOrdered[k];
            List<int> bucket = strongBuckets[key];
            bucket.Sort((a, b) => CompareRootOrder(rows[a], rows[b]));
            int rootIndex = bucket[0];
            for (int b = 1; b < bucket.Count; b++)
            {
                if (PreferRoot(rows[bucket[b]], rows[rootIndex]))
                {
                    rootIndex = bucket[b];
                }
            }

            var group = new TreeGroup
            {
                Key = key,
                Root = rows[rootIndex],
                IsWindowApp = false,
                FirstIndex = int.MaxValue,
            };
            var directMembers = new int[bucket.Count];
            for (int b = 0; b < bucket.Count; b++)
            {
                int index = bucket[b];
                directMembers[b] = index;
                ProcessGroupReason reason;
                if (index == rootIndex)
                {
                    reason = rows[index].HasVisibleWindow ? ProcessGroupReason.MainWindow : ProcessGroupReason.GroupRoot;
                }
                else
                {
                    reason = StrongMemberReason(rows[index], sources[index], isStrong[index], key);
                }

                AddMember(group, index, reason, 0);
            }

            for (int b = 0; b < directMembers.Length; b++)
            {
                TraverseChildren(group, directMembers[b], 0);
            }

            if (group.Members.Count == 1 && !rows[group.Members[0].Index].HasVisibleWindow)
            {
                TreeMember only = group.Members[0];
                data.Membership.Remove(only.Row.Key);
                rowKeys[only.Row.Key] = key;
                data.Singles.Add(new SingleRowInfo(only.Row, only.Index));
                continue;
            }

            group.Members.Sort((a, b) => CompareRootOrder(a.Row, b.Row));
            group.Primary = PickGroupPrimary(group);
            data.Groups.Add(group);
            for (int m = 0; m < group.Members.Count; m++)
            {
                rowKeys[group.Members[m].Row.Key] = group.Key;
            }
        }

        // 2. Ordinary tree roots, deterministic order.
        var roots = new List<int>(count);
        for (int i = 0; i < count; i++)
        {
            if (!isSystemHost[i] && parent[i] == -1)
            {
                roots.Add(i);
            }
        }

        roots.Sort((a, b) => CompareRootOrder(rows[a], rows[b]));

        // 2a. Foreground roots with a real visible window are application entry points. Roots sharing
        //     the same fallback identity key in one session merge; descendants without strong identity
        //     follow their tree root. Different strong descendants were already isolated above.
        var visibleGroups = new List<TreeGroup>();
        for (int r = 0; r < roots.Count; r++)
        {
            int rootIndex = roots[r];
            if (consumed[rootIndex] || !rows[rootIndex].HasVisibleWindow)
            {
                continue;
            }

            string key = identityKeys[rootIndex]
                ?? Grouping.ProcessFallbackKey(rows[rootIndex].SessionId, rows[rootIndex].Pid, rows[rootIndex].Key.CreationTime100ns);
            if (identityKeys[rootIndex] is null)
            {
                identityKeys[rootIndex] = key;
                sources[rootIndex] = ProcessIdentitySource.ProcessTree;
            }

            if (!TryGetGroup(data.Groups, key, out TreeGroup? group) || group is null)
            {
                group = new TreeGroup
                {
                    Key = key,
                    Root = rows[rootIndex],
                    IsWindowApp = true,
                    FirstIndex = int.MaxValue,
                };
                data.Groups.Add(group);
                visibleGroups.Add(group);
            }

            AddMember(group, rootIndex, ProcessGroupReason.MainWindow, 0);
        }

        for (int g = 0; g < visibleGroups.Count; g++)
        {
            TreeGroup group = visibleGroups[g];
            var seed = new TreeMember[group.Members.Count];
            group.Members.CopyTo(seed);
            for (int m = 0; m < seed.Length; m++)
            {
                TraverseChildren(group, seed[m].Index, seed[m].Depth);
            }

            group.Members.Sort((a, b) => CompareRootOrder(a.Row, b.Row));
            group.Primary = PickGroupPrimary(group);
            for (int m = 0; m < group.Members.Count; m++)
            {
                rowKeys[group.Members[m].Row.Key] = group.Key;
            }
        }

        // 2b. Background/remaining ordinary trees stay independent instead of merging globally by
        //     executable name. A tree with descendants becomes a background group; lone rows stay plain.
        for (int r = 0; r < roots.Count; r++)
        {
            int rootIndex = roots[r];
            if (consumed[rootIndex] || rows[rootIndex].HasVisibleWindow)
            {
                continue;
            }

            string baseKey = identityKeys[rootIndex]
                ?? Grouping.ProcessFallbackKey(rows[rootIndex].SessionId, rows[rootIndex].Pid, rows[rootIndex].Key.CreationTime100ns);
            if (TryGetGroup(data.Groups, baseKey, out TreeGroup? foreground) && foreground is not null && foreground.IsWindowApp)
            {
                // Same normalized path identity as a visible app: the background helper tree joins
                // that app group instead of starting a duplicate group. Independent background trees
                // with the same exe name/path but no foreground app stay separate below.
                AddMember(foreground, rootIndex, ProcessGroupReason.SameExecutable, 0);
                TraverseChildren(foreground, rootIndex, 0);
                foreground.Members.Sort((a, b) => CompareRootOrder(a.Row, b.Row));
                foreground.Primary = PickGroupPrimary(foreground);
                for (int m = 0; m < foreground.Members.Count; m++)
                {
                    rowKeys[foreground.Members[m].Row.Key] = foreground.Key;
                }

                continue;
            }

            string key = AllocateInternalTreeKey(data.Groups, rowKeys, baseKey, rows[rootIndex].Pid);
            var group = new TreeGroup
            {
                Key = key,
                Root = rows[rootIndex],
                IsWindowApp = false,
                FirstIndex = int.MaxValue,
            };
            AddMember(group, rootIndex, ProcessGroupReason.GroupRoot, 0);
            TraverseChildren(group, rootIndex, 0);
            if (group.Members.Count == 1)
            {
                data.Membership.Remove(rows[rootIndex].Key);
                rowKeys[rows[rootIndex].Key] = GroupKeyOf(rows[rootIndex], ProcessGroupingMode.AppIdentityTree);
                data.Singles.Add(new SingleRowInfo(rows[rootIndex], rootIndex));
                continue;
            }

            group.Members.Sort((a, b) => CompareRootOrder(a.Row, b.Row));
            group.Primary = PickGroupPrimary(group);
            data.Groups.Add(group);
            for (int m = 0; m < group.Members.Count; m++)
            {
                rowKeys[group.Members[m].Row.Key] = group.Key;
            }
        }

        // 3. System hosts (always Windows/boundary singles), cycle leftovers and any unconsumed rows.
        for (int i = 0; i < count; i++)
        {
            if (consumed[i])
            {
                continue;
            }

            consumed[i] = true;
            data.Membership.Remove(rows[i].Key);
            rowKeys[rows[i].Key] = GroupKeyOf(rows[i], ProcessGroupingMode.AppIdentityTree);
            data.Singles.Add(new SingleRowInfo(rows[i], i));
        }

        return new ProcessGroupingModel(data, rows, rowKeys, rowIndices);
    }

    private static ProcessGroupReason StrongMemberReason(
        ProcessRowView row,
        ProcessIdentitySource source,
        bool isStrong,
        string groupKey)
    {
        if (isStrong)
        {
            if (source == ProcessIdentitySource.WorkUnitOwner)
            {
                return ProcessGroupReason.WorkUnitOwner;
            }

            if (source == ProcessIdentitySource.AppUserModelId
                || groupKey.StartsWith(Grouping.AppUserModelPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return ProcessGroupReason.AppUserModelId;
            }

            return ProcessGroupReason.PackageIdentity;
        }

        return ProcessGroupReason.SameExecutable;
    }

    private static bool PreferRoot(ProcessRowView candidate, ProcessRowView current)
    {
        if (candidate.HasVisibleWindow != current.HasVisibleWindow)
        {
            return candidate.HasVisibleWindow;
        }

        if (candidate.SessionId != current.SessionId)
        {
            bool candidateUserSession = candidate.SessionId != 0;
            bool currentUserSession = current.SessionId != 0;
            if (candidateUserSession != currentUserSession)
            {
                return candidateUserSession;
            }
        }

        long candidateCreation = candidate.Key.CreationTime100ns;
        long currentCreation = current.Key.CreationTime100ns;
        if (candidateCreation != currentCreation)
        {
            return candidateCreation < currentCreation;
        }

        return candidate.Pid < current.Pid;
    }

    private static int CompareRootOrder(ProcessRowView left, ProcessRowView right)
    {
        int pid = left.Pid.CompareTo(right.Pid);
        return pid != 0 ? pid : left.Key.CreationTime100ns.CompareTo(right.Key.CreationTime100ns);
    }

    private static bool TryGetGroup(List<TreeGroup> groups, string key, out TreeGroup? group)
    {
        for (int i = 0; i < groups.Count; i++)
        {
            if (string.Equals(groups[i].Key, key, StringComparison.OrdinalIgnoreCase))
            {
                group = groups[i];
                return true;
            }
        }

        group = null;
        return false;
    }

    private static string AllocateInternalTreeKey(
        List<TreeGroup> groups,
        Dictionary<ProcessKey, string> rowKeys,
        string baseKey,
        uint rootPid)
    {
        if (!KeyInUse(groups, rowKeys, baseKey))
        {
            return baseKey;
        }

        string candidate = baseKey + " (" + rootPid.ToString(CultureInfo.InvariantCulture) + ")";
        if (!KeyInUse(groups, rowKeys, candidate))
        {
            return candidate;
        }

        for (int suffix = 2; ; suffix++)
        {
            string next = candidate + " #" + suffix.ToString(CultureInfo.InvariantCulture);
            if (!KeyInUse(groups, rowKeys, next))
            {
                return next;
            }
        }
    }

    /// <summary>
    /// A tree group's internal key must never reuse a key already assigned to another group or to
    /// a single row: selection and display lookups otherwise treat independent processes as members.
    /// </summary>
    private static bool KeyInUse(List<TreeGroup> groups, Dictionary<ProcessKey, string> rowKeys, string key)
    {
        if (TryGetGroup(groups, key, out _))
        {
            return true;
        }

        foreach (string assigned in rowKeys.Values)
        {
            if (string.Equals(assigned, key, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsInsidePackageDirectory(string? packageFilePath, string? childPath)
    {
        if (string.IsNullOrWhiteSpace(packageFilePath) || string.IsNullOrWhiteSpace(childPath))
        {
            return false;
        }

        string? directory = Path.GetDirectoryName(packageFilePath);
        if (string.IsNullOrWhiteSpace(directory))
        {
            return false;
        }

        string prefix = directory.TrimEnd('\\') + "\\";
        return childPath!.Length > prefix.Length
            && childPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private static ProcessViewRow[] BuildUnifiedAppIdentityTreeView(
        IReadOnlyList<ProcessRowView> rows,
        ProcessGroupingModel model,
        string? query,
        ProcessSort sort,
        IReadOnlySet<string>? collapsedGroups,
        IReadOnlySet<string>? expandedGroups,
        ProcessPartitionMode partitionMode)
    {
        TreeGroupingModel data = model.Data;
        var appItems = new List<ViewItem>();
        var backgroundItems = new List<ViewItem>();
        var windowsItems = new List<ViewItem>();
        var comparer = new TreeMemberComparer { Sort = sort };
        var retainedMembers = new List<TreeMember[]>(data.Groups.Count);
        bool searching = query is not null;
        try
        {
            for (int g = 0; g < data.Groups.Count; g++)
            {
                TreeGroup group = data.Groups[g];
                ProcessSearchMatchField headerMatch = ProcessSearchMatchField.None;
                ProcessRowView headerSource = default;
                bool singleWindowApp = group.IsWindowApp && group.Members.Count == 1;
                bool expanded = searching || (expandedGroups is not null
                    ? expandedGroups.Contains(group.Key)
                    : collapsedGroups is null || !collapsedGroups.Contains(group.Key));

                if (query is null && singleWindowApp)
                {
                    TreeMember only = group.Members[0];
                    ProcessRow display = WithApplicationTitle(only.Row, group.Key);
                    var singleView = new ProcessRowView(display);
                    appItems.Add(new ViewItem
                    {
                        SortView = singleView,
                        FirstIndex = only.Index,
                        IsGroup = false,
                        Aggregate = display,
                        Single = singleView,
                        Key = group.Key,
                        IsWindowApp = true,
                        SearchMatch = ProcessSearchMatchField.None,
                        SearchMatchSource = only.Row,
                    });
                    continue;
                }

                TreeMember[] members = s_emptyMembers;
                int memberCount = 0;
                bool retainMembers;
                if (query is not null)
                {
                    ProcessSearchMatchField wholeField = MatchField(group.Root, query);
                    bool whole = wholeField != ProcessSearchMatchField.None;
                    headerSource = group.Root;
                    if (!whole && group.Primary.IsValid)
                    {
                        wholeField = MatchField(group.Primary, query);
                        whole = wholeField != ProcessSearchMatchField.None;
                        headerSource = group.Primary;
                    }

                    int capacity = group.Members.Count;
                    if (whole)
                    {
                        headerMatch = wholeField;
                        memberCount = capacity;
                        if (memberCount > 0)
                        {
                            members = s_treeMemberPool.Rent(memberCount);
                            for (int m = 0; m < memberCount; m++)
                            {
                                TreeMember member = group.Members[m];
                                ProcessSearchMatchField memberMatch = MatchField(member.Row, query);
                                members[m] = memberMatch == ProcessSearchMatchField.None
                                    ? member
                                    : member with { SearchMatch = memberMatch };
                            }
                        }
                    }
                    else
                    {
                        if (capacity > 0)
                        {
                            members = s_treeMemberPool.Rent(capacity);
                            for (int m = 0; m < capacity; m++)
                            {
                                TreeMember member = group.Members[m];
                                ProcessSearchMatchField memberMatch = MatchField(member.Row, query);
                                if (memberMatch != ProcessSearchMatchField.None)
                                {
                                    members[memberCount++] = member with { SearchMatch = memberMatch };
                                }
                            }
                        }
                    }

                    if (memberCount == 0)
                    {
                        if (capacity > 0)
                        {
                            s_treeMemberPool.Return(members, clearArray: true);
                        }

                        continue;
                    }

                    SortTreeMembers(members, memberCount, sort, comparer);
                    retainMembers = true;
                }
                else
                {
                    memberCount = group.Members.Count;
                    if (memberCount > 0)
                    {
                        members = s_treeMemberPool.Rent(memberCount);
                        for (int m = 0; m < memberCount; m++)
                        {
                            members[m] = group.Members[m];
                        }

                        SortTreeMembers(members, memberCount, sort, comparer);
                    }

                    retainMembers = expanded;
                }

                if (singleWindowApp)
                {
                    TreeMember only = members[0];
                    ProcessRow display = WithApplicationTitle(only.Row, group.Key);
                    var singleView = new ProcessRowView(display);
                    ProcessSearchMatchField singleMatch = headerMatch != ProcessSearchMatchField.None ? headerMatch : only.SearchMatch;
                    appItems.Add(new ViewItem
                    {
                        SortView = singleView,
                        FirstIndex = only.Index,
                        IsGroup = false,
                        Aggregate = display,
                        Single = singleView,
                        Key = group.Key,
                        IsWindowApp = true,
                        SearchMatch = singleMatch,
                        SearchMatchSource = headerSource.IsValid ? headerSource : only.Row,
                    });
                    if (memberCount > 0)
                    {
                        s_treeMemberPool.Return(members, clearArray: true);
                    }

                    continue;
                }

                ReadOnlySpan<TreeMember> memberSpan = members.AsSpan(0, memberCount);
                ProcessRowView statusRow = PickStatusRow(group, memberSpan);
                ProcessRow aggregate = AggregateTree(group, memberSpan, statusRow);
                int firstIndex = int.MaxValue;
                for (int m = 0; m < memberCount; m++)
                {
                    if (members[m].Index < firstIndex)
                    {
                        firstIndex = members[m].Index;
                    }
                }

                var item = new ViewItem
                {
                    SortView = new ProcessRowView(aggregate),
                    FirstIndex = firstIndex,
                    IsGroup = true,
                    Aggregate = aggregate,
                    Key = group.Key,
                    IconKey = PickIconKey(group, memberSpan),
                    Members = expanded && retainMembers && memberCount > 0 ? members : s_emptyMembers,
                    MemberCount = memberCount,
                    IsWindowApp = group.IsWindowApp,
                    SearchMatch = headerMatch,
                    SearchMatchSource = headerSource,
                };
                if (expanded && retainMembers && memberCount > 0)
                {
                    retainedMembers.Add(members);
                }
                else if (memberCount > 0)
                {
                    s_treeMemberPool.Return(members, clearArray: true);
                }

                if (group.IsWindowApp)
                {
                    appItems.Add(item);
                }
                else if (IsWindowsProcess(group.Root))
                {
                    windowsItems.Add(item);
                }
                else
                {
                    backgroundItems.Add(item);
                }
            }

            for (int s = 0; s < data.Singles.Count; s++)
            {
                SingleRowInfo single = data.Singles[s];
                if (query is not null && !Matches(single.Row, query))
                {
                    continue;
                }

                bool isWindows = IsWindowsProcess(single.Row);
                string singleKey = model.TryGetRowGroupKey(single.Row.Key, out string resolvedSingleKey)
                    ? resolvedSingleKey
                    : GroupKeyOf(single.Row, ProcessGroupingMode.AppIdentityTree);
                ViewItem item = SingleViewItem(single.Row, single.Index, isWindows, ProcessGroupingMode.AppIdentityTree, query, singleKey);
                if (isWindows)
                {
                    windowsItems.Add(item);
                }
                else if (single.Row.HasVisibleWindow)
                {
                    appItems.Add(item);
                }
                else
                {
                    backgroundItems.Add(item);
                }
            }

            return EmitItems(appItems, backgroundItems, windowsItems, sort, collapsedGroups, expandedGroups, query is not null, ProcessGroupingMode.AppIdentityTree, partitionMode);
        }
        finally
        {
            for (int i = 0; i < retainedMembers.Count; i++)
            {
                s_treeMemberPool.Return(retainedMembers[i], clearArray: true);
            }
        }
    }

    private static bool HasUserPackageIdentity(ProcessRowView row)
    {
        if (Grouping.IsSystemHostProcess(row.Name, row.Path))
        {
            return false;
        }

        return !string.IsNullOrEmpty(row.PackageGroupKey)
            || row.IdentitySource is ProcessIdentitySource.PackageIdentity or ProcessIdentitySource.AppUserModelId
            || (row.GroupKey is not null && Grouping.IsPackageKey(row.GroupKey));
    }

    private static bool IsWindowsSystemPath(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return false;
        }

        return path.Contains(@"\Windows\System32\", StringComparison.OrdinalIgnoreCase)
            || path.Contains(@"\Windows\SysWOW64\", StringComparison.OrdinalIgnoreCase)
            || path.Contains(@"\Windows\WinSxS\", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsUnderWindowsDirectory(string? path) => Grouping.IsUnderWindowsDirectory(path);
}
