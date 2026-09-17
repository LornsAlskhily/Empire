public class PathNode
{
    public TilePosition Position { get; set; }
    // Kept as double: truncating fractional terrain costs (1.5 forest, 2.0 hills)
    // to int made the open set order nodes by X/Y instead of by cost.
    public double FScore { get; set; }
    
    public PathNode(TilePosition position, double fScore)
    {
        Position = position;
        FScore = fScore;
    }
}
