using System;

namespace StarDiscovery.Core
{
    /// <summary>Easy: the line names it, no proof, half pay. Normal: a hint, full pay. Hard: no line, full pay.</summary>
    public enum GameMode { Easy, Normal, Hard }

    public static class ModeRules
    {
        /// <summary>Easy pays half; so does anything the Easy line has named (bodyId), whatever the mode now.</summary>
        public static bool HalfPay(PlayerProgress p, string bodyId) =>
            p.Mode == GameMode.Easy || (bodyId != null && p.EasyNamed != null && p.EasyNamed.Contains(bodyId));

        /// <summary>
        /// What a money gain pays: unchanged when zero or less, else halved (rounded down) when HalfPay or half (money
        /// kept at the Easy rate, LiveSky.PayPending).
        /// </summary>
        public static int Scale(PlayerProgress p, int money, string bodyId = null, bool half = false) =>
            money <= 0 || !(half || HalfPay(p, bodyId)) ? money : money / 2;

        /// <summary>Adds the scaled money to the player's money, never below $0, and returns the change made.</summary>
        public static int Pay(PlayerProgress p, int money, string bodyId = null, bool half = false)
        {
            int paid = Math.Max(Scale(p, money, bodyId, half), -p.Money);
            p.Money += paid;
            return paid;
        }

        public static void SetMode(PlayerProgress p, GameMode m)
        {
            p.Mode = m;
            p.ModeChosen = true;
            GuideFlow.Refresh(p);
        }

        public static bool SkipsProof(PlayerProgress p) => p.Mode == GameMode.Easy;

        public static bool HasLookLine(GameMode m) => m != GameMode.Hard;
    }
}
