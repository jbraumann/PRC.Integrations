namespace PRC.Unity
{
    /// <summary>The robot's manufacturer, as far as it changes how a task is written.</summary>
    public enum PrcVendor
    {
        Kuka,
        UniversalRobots,
        Abb,
        Fanuc,
        Neura,
        Igus,
        Other
    }

    public static class PrcVendors
    {
        /// <summary>The manufacturer of a preset class, e.g. "KUKA.KUKA_KR610R11002": the part before the dot.</summary>
        public static PrcVendor Of(string presetClass)
        {
            string prefix = (presetClass ?? "").Split('.')[0].ToUpperInvariant();
            switch (prefix)
            {
                case "KUKA": return PrcVendor.Kuka;
                case "UR": return PrcVendor.UniversalRobots;
                case "ABB": return PrcVendor.Abb;
                case "FANUC": return PrcVendor.Fanuc;
                case "NEURA": return PrcVendor.Neura;
                case "IGUS": return PrcVendor.Igus;
                default: return PrcVendor.Other;
            }
        }
    }
}
