using System;
using System.Collections.Generic;

namespace Harbor;

public sealed class Stability
{
    private const int MaxEmittedVersions = 4096;

    private Dictionary<string, PendingObservation> _pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<VersionKey> _emitted = new(VersionKeyComparer.Instance);
    private readonly Queue<VersionKey> _emittedOrder = new();

    public void Reset()
    {
        _pending.Clear();
        _emitted.Clear();
        _emittedOrder.Clear();
    }

    public List<Plan> Tick(IEnumerable<Plan> snapshot, ISet<string> excluded)
    {
        var emittedNow = new List<Plan>();

        if (snapshot is null)
        {
            _pending.Clear();
            return emittedNow;
        }

        var excludedLookup = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (excluded is not null)
        {
            foreach (string item in excluded)
            {
                if (!string.IsNullOrEmpty(item))
                {
                    excludedLookup.Add(item);
                }
            }
        }

        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var nextPending = new Dictionary<string, PendingObservation>(StringComparer.OrdinalIgnoreCase);

        foreach (Plan? plan in snapshot)
        {
            if (plan is null)
            {
                continue;
            }

            string? source = plan.Source;
            if (string.IsNullOrEmpty(source))
            {
                continue;
            }

            if (!seenPaths.Add(source))
            {
                continue;
            }

            if (!string.Equals(plan.Status, "Ready", StringComparison.Ordinal))
            {
                continue;
            }

            string identity = plan.Identity ?? string.Empty;
            if (identity.Length == 0)
            {
                continue;
            }

            if (excludedLookup.Contains(source) || excludedLookup.Contains(identity))
            {
                continue;
            }

            string stamp = plan.Stamp ?? string.Empty;
            string revision = plan.Revision ?? string.Empty;
            var version = new VersionKey(source, identity, stamp, revision);

            if (_pending.TryGetValue(source, out PendingObservation? previous) &&
                previous is not null &&
                previous.Matches(identity, stamp, revision))
            {
                bool alreadyEmitted = previous.Emitted || _emitted.Contains(version);
                if (!alreadyEmitted)
                {
                    _emitted.Add(version);
                    _emittedOrder.Enqueue(version);

                    while (_emittedOrder.Count > MaxEmittedVersions)
                    {
                        VersionKey expired = _emittedOrder.Dequeue();
                        _emitted.Remove(expired);
                    }

                    emittedNow.Add(plan);
                }

                nextPending[source] = new PendingObservation(identity, stamp, revision, emitted: true);
            }
            else
            {
                nextPending[source] = new PendingObservation(identity, stamp, revision, emitted: false);
            }
        }

        _pending = nextPending;
        return emittedNow;
    }

    private sealed class PendingObservation
    {
        public PendingObservation(string identity, string stamp, string revision, bool emitted)
        {
            Identity = identity;
            Stamp = stamp;
            Revision = revision;
            Emitted = emitted;
        }

        public string Identity { get; }

        public string Stamp { get; }

        public string Revision { get; }

        public bool Emitted { get; }

        public bool Matches(string identity, string stamp, string revision)
        {
            return string.Equals(Identity, identity, StringComparison.Ordinal)
                && string.Equals(Stamp, stamp, StringComparison.Ordinal)
                && string.Equals(Revision, revision, StringComparison.Ordinal);
        }
    }

    private readonly record struct VersionKey(string Path, string Identity, string Stamp, string Revision);

    private sealed class VersionKeyComparer : IEqualityComparer<VersionKey>
    {
        public static readonly VersionKeyComparer Instance = new();

        public bool Equals(VersionKey x, VersionKey y)
        {
            return StringComparer.OrdinalIgnoreCase.Equals(x.Path, y.Path)
                && StringComparer.Ordinal.Equals(x.Identity, y.Identity)
                && StringComparer.Ordinal.Equals(x.Stamp, y.Stamp)
                && StringComparer.Ordinal.Equals(x.Revision, y.Revision);
        }

        public int GetHashCode(VersionKey obj)
        {
            var hash = new HashCode();
            hash.Add(obj.Path, StringComparer.OrdinalIgnoreCase);
            hash.Add(obj.Identity, StringComparer.Ordinal);
            hash.Add(obj.Stamp, StringComparer.Ordinal);
            hash.Add(obj.Revision, StringComparer.Ordinal);
            return hash.ToHashCode();
        }
    }
}
