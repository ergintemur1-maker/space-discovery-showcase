using System;

namespace StarDiscovery.Core
{
    public static class NewGame
    {
        public static PlayerProgress Create(ContentDb c)
        {
            var cfg = c.Data.Config;
            if (cfg.StartUtc.Kind != DateTimeKind.Utc)
                throw new ArgumentException("Config.StartUtc must have Kind Utc.", nameof(c));

            var p = new PlayerProgress
            {
                Money = cfg.StartMoney,
                LocationId = cfg.StartLocationId,
                TelescopeId = cfg.StarterTelescopeId,
                JdUt = AstroTime.JulianDay(cfg.StartUtc),
                TutorialStep = 0,
                ModeChosen = false,
            };
            if (cfg.StartLocationId != null) p.Owned.Add(cfg.StartLocationId);
            if (cfg.StarterTelescopeId != null) p.Owned.Add(cfg.StarterTelescopeId);
            foreach (var e in cfg.StarterEyepieceIds) p.Owned.Add(e);
            if (cfg.StarterEyepieceIds.Length > 0) p.EyepieceId = cfg.StarterEyepieceIds[0];
            return p;
        }
    }
}
