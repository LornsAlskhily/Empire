public enum AutomaticOrderType
{
    None,
    ReturnToBase,
    Patrol,
    BombingRun,
    MoveTo
}

public class AutomaticOrder
{
    public Unit Unit { get; set; }
    public TilePosition Destination { get; set; }
    public AutomaticOrderType OrderType { get; set; }
    public List<TilePosition> CurrentPath { get; set; }
    public int PathIndex { get; set; }
    
    // For patrol orders
    public List<TilePosition> PatrolWaypoints { get; set; }
    public int CurrentWaypointIndex { get; set; }

    // A patrolling aircraft that has left its route to refuel at the nearest base or city.
    // CurrentPath then leads there; the patrol resumes from the same waypoint afterwards.
    public bool RefuelDetour { get; set; }

    // For bombing run orders
    public List<Unit> Escorts { get; set; }
    public bool HasTanker { get; set; }
    public Unit TankerUnit { get; set; }

    // The bomber carries the player's hydrogen bomb: a certain hit for Game.HydrogenBombDamage
    public bool HydrogenBomb { get; set; }

    public AutomaticOrder(Unit unit, TilePosition destination, AutomaticOrderType orderType)
    {
        Unit = unit;
        Destination = destination;
        OrderType = orderType;
        CurrentPath = new List<TilePosition>();
        PathIndex = 0;
        PatrolWaypoints = new List<TilePosition>();
        CurrentWaypointIndex = 0;
        Escorts = new List<Unit>();
        HasTanker = false;
    }
    
    public bool IsComplete()
    {
        // Patrol orders never complete, they cycle
        if (OrderType == AutomaticOrderType.Patrol)
            return false;
            
        return Unit.Position.Equals(Destination) || PathIndex >= CurrentPath.Count;
    }
}