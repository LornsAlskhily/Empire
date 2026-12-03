public class Map
{
    public int Width { get; set; }
    public int Height { get; set; }
    private Tile[,] tiles;
    
    public Map(int width, int height)
    {
        Width = width;
        Height = height;
        tiles = new Tile[width, height];
        
        InitializeTiles();
    }
    
    private void InitializeTiles()
    {
        for (int x = 0; x < Width; x++)
        {
            for (int y = 0; y < Height; y++)
            {
                tiles[x, y] = new Tile(
                    new TilePosition(x, y), 
                    TerrainType.Ocean); // Default to ocean, will be set during map generation
            }
        }
    }
    
    public bool IsValidPosition(TilePosition pos)
    {
        return pos.X >= 0 && pos.X < Width && pos.Y >= 0 && pos.Y < Height;
    }
    
    public Tile GetTile(TilePosition pos)
    {
        if (!IsValidPosition(pos))
            return null;
        
        return tiles[pos.X, pos.Y];
    }
    
    public void SetTile(TilePosition pos, Tile tile)
    {
        if (IsValidPosition(pos))
        {
            tiles[pos.X, pos.Y] = tile;
        }
    }
    
    public List<Tile> GetNeighbors(TilePosition pos)
    {
        var neighbors = new List<Tile>();
    
        // Include all 8 directions (orthogonal + diagonal)
        int[] dx = { -1, 0, 1, 0, -1, 1, -1, 1 };
        int[] dy = { 0, 1, 0, -1, -1, -1, 1, 1 };
    
        for (int i = 0; i < 8; i++)
        {
            var neighborPos = new TilePosition(pos.X + dx[i], pos.Y + dy[i]);
            if (IsValidPosition(neighborPos))
            {
                neighbors.Add(GetTile(neighborPos));
            }
        }
    
        return neighbors;
    }
    
    public List<Tile> GetTilesInRadius(TilePosition center, int radius)
    {
        var tiles = new List<Tile>();
    
        for (int x = center.X - radius; x <= center.X + radius; x++)
        {
            for (int y = center.Y - radius; y <= center.Y + radius; y++)
            {
                var pos = new TilePosition(x, y);
                if (IsValidPosition(pos))
                {
                    int distance = Math.Max(Math.Abs(x - center.X), Math.Abs(y - center.Y));
                    if (distance <= radius)
                    {
                        tiles.Add(GetTile(pos));
                    }
                }
            }
        }
    
        return tiles;
    }
    
    public bool HasLineOfSight(TilePosition from, TilePosition to)
    {
        // Bresenham's line algorithm to check if mountains block line of sight
        int x0 = from.X;
        int y0 = from.Y;
        int x1 = to.X;
        int y1 = to.Y;
        
        int dx = Math.Abs(x1 - x0);
        int dy = Math.Abs(y1 - y0);
        int sx = x0 < x1 ? 1 : -1;
        int sy = y0 < y1 ? 1 : -1;
        int err = dx - dy;
        
        while (true)
        {
            var currentPos = new TilePosition(x0, y0);
            var tile = GetTile(currentPos);
            
            // Mountains block line of sight
            if (tile != null && tile.Terrain == TerrainType.Mountain && 
                (x0 != from.X || y0 != from.Y) && 
                (x0 != to.X || y0 != to.Y))
            {
                return false;
            }
            
            if (x0 == x1 && y0 == y1)
                break;
            
            int e2 = 2 * err;
            if (e2 > -dy)
            {
                err -= dy;
                x0 += sx;
            }
            if (e2 < dx)
            {
                err += dx;
                y0 += sy;
            }
        }
        
        return true;
    }
    
    public List<TilePosition> FindPath(TilePosition start, TilePosition goal, Unit unit)
    {
        // Nothing on the ground slows or stops an aircraft: every tile costs it 1 and it may
        // enter any of them. So its shortest path is the straight line, and no search is
        // needed. (The search found a path of the same length, but which of the many equal
        // ones it picked was arbitrary and often visibly bent.)
        if (unit is AirUnit && IsValidPosition(start) && IsValidPosition(goal))
            return StraightLine(start, goal);

        // A* pathfinding - diagonal movement costs same as horizontal (terrain-based only)
        var openSet = new SortedSet<PathNode>(new PathNodeComparer());
        var closedSet = new HashSet<TilePosition>();
        var cameFrom = new Dictionary<TilePosition, TilePosition>();
        var gScore = new Dictionary<TilePosition, double>();
        var fScore = new Dictionary<TilePosition, double>();
        
        gScore[start] = 0;
        fScore[start] = Heuristic(start, goal);
        openSet.Add(new PathNode(start, fScore[start]));
        
        while (openSet.Count > 0)
        {
            var current = openSet.Min;
            openSet.Remove(current);
            
            if (current.Position.Equals(goal))
            {
                return ReconstructPath(cameFrom, current.Position);
            }
            
            closedSet.Add(current.Position);
            
            foreach (var neighbor in GetNeighbors(current.Position))
            {
                if (closedSet.Contains(neighbor.Position))
                    continue;
                
                if (!neighbor.CanUnitEnter(unit))
                    continue;
                
                // Movement cost is based on terrain only - no diagonal penalty
                double moveCost = neighbor.GetMovementCost(unit);
                
                double tentativeGScore = gScore[current.Position] + moveCost;
                
                if (!gScore.ContainsKey(neighbor.Position) || tentativeGScore < gScore[neighbor.Position])
                {
                    cameFrom[neighbor.Position] = current.Position;
                    gScore[neighbor.Position] = tentativeGScore;
                    fScore[neighbor.Position] = tentativeGScore + Heuristic(neighbor.Position, goal);
                    
                    openSet.Add(new PathNode(neighbor.Position, fScore[neighbor.Position]));
                }
            }
        }
        
        return new List<TilePosition>(); // No path found
    }
        
    /// <summary>
    /// The tiles from start to goal in a straight line, both ends included. It takes as
    /// many steps as the larger of the x and y gaps, which is the fewest possible when a
    /// diagonal step costs the same as a straight one, and each step moves to a neighbour.
    /// </summary>
    public static List<TilePosition> StraightLine(TilePosition start, TilePosition goal)
    {
        int dx = goal.X - start.X, dy = goal.Y - start.Y;
        int steps = Math.Max(Math.Abs(dx), Math.Abs(dy));
        var line = new List<TilePosition>(steps + 1) { start };
        for (int i = 1; i <= steps; i++)
            line.Add(new TilePosition(
                start.X + (int)Math.Round(dx * (double)i / steps, MidpointRounding.AwayFromZero),
                start.Y + (int)Math.Round(dy * (double)i / steps, MidpointRounding.AwayFromZero)));
        return line;
    }

    private bool IsDiagonal(TilePosition from, TilePosition to)
    {
        int dx = Math.Abs(to.X - from.X);
        int dy = Math.Abs(to.Y - from.Y);
        return dx == 1 && dy == 1;
    }

    private int Heuristic(TilePosition a, TilePosition b)
    {
        // Chebyshev distance: movement is 8-directional and a diagonal step costs the
        // same as a straight one, so this is the tightest admissible estimate.
        // (Manhattan overestimated by up to 2× and produced detours around obstacles.)
        int dx = Math.Abs(a.X - b.X);
        int dy = Math.Abs(a.Y - b.Y);
        return Math.Max(dx, dy);
    }

    private List<TilePosition> ReconstructPath(Dictionary<TilePosition, TilePosition> cameFrom, TilePosition current)
    {
        var path = new List<TilePosition> { current };
        
        while (cameFrom.ContainsKey(current))
        {
            current = cameFrom[current];
            path.Insert(0, current);
        }
        
        return path;
    }
}