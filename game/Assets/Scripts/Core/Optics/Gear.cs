namespace StarDiscovery.Core
{
    public sealed class TelescopeSpec
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public double ApertureMm { get; set; }
        public double FocalLengthMm { get; set; }
        public double FinderFovDeg { get; set; }
        public double FinderMagnification { get; set; }
        public OpticalDesign Design { get; set; } = OpticalDesign.Refractor;
        public bool HasDiagonal { get; set; } = true;
    }

    public enum OpticalDesign { Refractor, Newtonian }

    public sealed class EyepieceSpec
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public double FocalLengthMm { get; set; }
        public double ApparentFovDeg { get; set; }
    }

    public enum VisibleShape { Point, SmallDisc, LargeDisc }

    /// <summary>What the player says of the shape. The size of a ball is measured (VisibleShape), never judged.</summary>
    public enum ShapeSeen { Dot, Ball }

    public enum BodyType { Star, Sun, Moon, Planet }
}
