namespace StarDiscovery.Core
{
    /// <summary>Decides when a look line appears and goes, so sweeping the view never flickers lines.</summary>
    public sealed class LookTimer
    {
        public const double ShowAfterSec = 0.5, HideAfterSec = 1.0;

        string _candidate;
        double _candidateSince;
        bool _hasLeft;
        double _leftAt;

        /// <summary>The body whose line is on screen now, or null.</summary>
        public string Shown { get; private set; }

        /// <summary>Feed the body under the view centre (or null) each frame; returns what to show.</summary>
        public string Update(string targetId, double nowSec)
        {
            if (targetId != _candidate) { _candidate = targetId; _candidateSince = nowSec; }

            if (Shown != null)
            {
                if (targetId == Shown) _hasLeft = false;
                else if (!_hasLeft) { _hasLeft = true; _leftAt = nowSec; }
            }

            if (targetId != null && targetId != Shown && nowSec - _candidateSince >= ShowAfterSec)
            {
                Shown = targetId;
                _hasLeft = false;
            }
            else if (Shown != null && _hasLeft && nowSec - _leftAt >= HideAfterSec)
            {
                Shown = null;
                _hasLeft = false;
            }
            return Shown;
        }
    }
}
