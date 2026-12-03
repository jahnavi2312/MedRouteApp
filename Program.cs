using System.Text.Json;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddCors();
var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();
app.UseCors(policy => policy.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader());

// --- Hospital Graph Instance ---
var hospitalGraph = new HospitalGraph();
hospitalGraph.SeedDefaultHospitalLayout();

// --- API Endpoints ---

// 1. Get all nodes
app.MapGet("/api/locations", () => Results.Ok(hospitalGraph.GetNodes()));

// 2. Get full graph infrastructure details (for the editor & dashboard)
app.MapGet("/api/graph-data", () => Results.Ok(hospitalGraph.GetGraphSnapshot()));

// 3. Add a new department/room
app.MapPost("/api/add-node", (NodeRequest req) =>
{
    if (string.IsNullOrWhiteSpace(req.Name)) return Results.BadRequest(new { error = "Node name cannot be blank." });
    hospitalGraph.AddNode(req.Name.Trim(), req.X, req.Y);
    return Results.Ok(new { message = $"Node '{req.Name}' registered successfully." });
});

// 4. Add or update a corridor/edge
app.MapPost("/api/add-edge", (EdgeRequest req) =>
{
    if (string.IsNullOrWhiteSpace(req.From) || string.IsNullOrWhiteSpace(req.To))
        return Results.BadRequest(new { error = "Source and Target nodes are required." });

    hospitalGraph.AddEdge(req.From.Trim(), req.To.Trim(), req.Weight, req.IsBlocked);
    return Results.Ok(new { message = $"Corridor between '{req.From}' and '{req.To}' updated." });
});

// 5. Toggle blocked corridor (maintenance)
app.MapPost("/api/toggle-block-edge", (BlockEdgeRequest req) =>
{
    bool updated = hospitalGraph.ToggleEdgeBlocked(req.From, req.To, req.IsBlocked);
    return updated ? Results.Ok(new { message = "Corridor status updated." }) : Results.NotFound(new { error = "Pathway not found." });
});

// 6. Route finding (Dijkstra, BFS, DFS, and A*)
app.MapPost("/api/route", (RouteRequest req) =>
{
    if (string.IsNullOrWhiteSpace(req.Source) || string.IsNullOrWhiteSpace(req.Destination))
        return Results.BadRequest(new { error = "Source and Destination must be provided." });

    if (req.Source.Equals(req.Destination, StringComparison.OrdinalIgnoreCase))
    {
        return Results.Ok(new RouteResponse(
            Path: new List<string> { req.Source },
            Distance: 0,
            AlgorithmUsed: req.Algorithm ?? "Direct",
            Message: "You are already at the selected destination."
        ));
    }

    var result = hospitalGraph.FindRoute(req.Source, req.Destination, req.Algorithm ?? "Dijkstra");
    if (result == null || result.Path.Count == 0)
    {
        return Results.NotFound(new { error = "No traversable path found between the selected locations (pathway might be blocked)." });
    }

    return Results.Ok(result);
});

app.Run();

// ==========================================
// MODELS & GRAPH IMPLEMENTATION
// ==========================================

public record RouteRequest(string Source, string Destination, string? Algorithm);
public record RouteResponse(List<string> Path, double Distance, string AlgorithmUsed, string Message);
public record NodeRequest(string Name, double X = 300, double Y = 300);
public record EdgeRequest(string From, string To, double Weight, bool IsBlocked = false);
public record BlockEdgeRequest(string From, string To, bool IsBlocked);

public class Edge
{
    public string Target { get; set; } = string.Empty;
    public double Weight { get; set; }
    public bool IsBlocked { get; set; } = false;
}

public class NodeInfo
{
    public string Name { get; set; } = string.Empty;
    public double X { get; set; }
    public double Y { get; set; }
}

public class HospitalGraph
{
    private readonly Dictionary<string, List<Edge>> _adjacencyList = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, NodeInfo> _nodeMetadata = new(StringComparer.OrdinalIgnoreCase);

    public void AddNode(string name, double x = 300, double y = 300)
    {
        if (!_adjacencyList.ContainsKey(name))
        {
            _adjacencyList[name] = new List<Edge>();
            _nodeMetadata[name] = new NodeInfo { Name = name, X = x, Y = y };
        }
    }

    public void AddEdge(string from, string to, double weight, bool isBlocked = false)
    {
        AddNode(from);
        AddNode(to);

        var existingFrom = _adjacencyList[from].FirstOrDefault(e => e.Target.Equals(to, StringComparison.OrdinalIgnoreCase));
        if (existingFrom != null) { existingFrom.Weight = weight; existingFrom.IsBlocked = isBlocked; }
        else { _adjacencyList[from].Add(new Edge { Target = to, Weight = weight, IsBlocked = isBlocked }); }

        var existingTo = _adjacencyList[to].FirstOrDefault(e => e.Target.Equals(from, StringComparison.OrdinalIgnoreCase));
        if (existingTo != null) { existingTo.Weight = weight; existingTo.IsBlocked = isBlocked; }
        else { _adjacencyList[to].Add(new Edge { Target = from, Weight = weight, IsBlocked = isBlocked }); }
    }

    public bool ToggleEdgeBlocked(string from, string to, bool isBlocked)
    {
        bool found = false;
        if (_adjacencyList.ContainsKey(from))
        {
            var edge = _adjacencyList[from].FirstOrDefault(e => e.Target.Equals(to, StringComparison.OrdinalIgnoreCase));
            if (edge != null) { edge.IsBlocked = isBlocked; found = true; }
        }
        if (_adjacencyList.ContainsKey(to))
        {
            var edge = _adjacencyList[to].FirstOrDefault(e => e.Target.Equals(from, StringComparison.OrdinalIgnoreCase));
            if (edge != null) { edge.IsBlocked = isBlocked; found = true; }
        }
        return found;
    }

    public List<string> GetNodes() => _adjacencyList.Keys.OrderBy(k => k).ToList();

    public object GetGraphSnapshot()
    {
        return new
        {
            Nodes = _nodeMetadata.Values.ToList(),
            Edges = _adjacencyList.SelectMany(kvp => kvp.Value.Select(e => new { From = kvp.Key, To = e.Target, e.Weight, e.IsBlocked }))
                                 .Where(e => string.Compare(e.From, e.To, StringComparison.OrdinalIgnoreCase) < 0)
                                 .ToList()
        };
    }

    public void SeedDefaultHospitalLayout()
    {
        // Default nodes with coordinates
        AddNode("Entrance", 100, 470);
        AddNode("Reception", 230, 370);
        AddNode("Pharmacy", 130, 220);
        AddNode("Corridor", 410, 290);
        AddNode("OPD", 410, 90);
        AddNode("Laboratory", 620, 290);
        AddNode("Emergency", 410, 490);
        AddNode("Radiology", 740, 150);
        AddNode("ICU", 820, 360);

        // Connections & walking distance (meters)
        AddEdge("Entrance", "Reception", 10);
        AddEdge("Reception", "Corridor", 15);
        AddEdge("Reception", "Pharmacy", 20);
        AddEdge("Corridor", "OPD", 25);
        AddEdge("Corridor", "Laboratory", 30);
        AddEdge("Corridor", "Emergency", 35);
        AddEdge("Laboratory", "ICU", 15);
        AddEdge("Laboratory", "Radiology", 20);
        AddEdge("Radiology", "ICU", 10);
        AddEdge("Emergency", "ICU", 40);
    }

    public RouteResponse? FindRoute(string source, string destination, string algorithm)
    {
        return algorithm.ToUpperInvariant() switch
        {
            "ASTAR" or "A*" => RunAStar(source, destination),
            "BFS" => RunBFS(source, destination),
            "DFS" => RunDFS(source, destination),
            _ => RunDijkstra(source, destination)
        };
    }

    // --- 1. DIJKSTRA'S ALGORITHM ---
    private RouteResponse? RunDijkstra(string start, string target)
    {
        var distances = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var previous = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var pq = new PriorityQueue<string, double>();

        foreach (var node in _adjacencyList.Keys)
        {
            distances[node] = double.PositiveInfinity;
            previous[node] = null;
        }

        distances[start] = 0;
        pq.Enqueue(start, 0);

        while (pq.Count > 0)
        {
            var current = pq.Dequeue();
            if (current.Equals(target, StringComparison.OrdinalIgnoreCase)) break;
            if (!_adjacencyList.ContainsKey(current)) continue;

            foreach (var edge in _adjacencyList[current])
            {
                if (edge.IsBlocked) continue; // Skip maintenance/blocked corridors

                var alt = distances[current] + edge.Weight;
                if (alt < distances[edge.Target])
                {
                    distances[edge.Target] = alt;
                    previous[edge.Target] = current;
                    pq.Enqueue(edge.Target, alt);
                }
            }
        }

        if (double.IsPositiveInfinity(distances[target])) return null;
        var path = ReconstructPath(previous, target);
        return new RouteResponse(path, distances[target], "Dijkstra's (Shortest Distance)", "Shortest route calculated.");
    }

    // --- 2. A* (A-STAR) ALGORITHM ---
    private RouteResponse? RunAStar(string start, string target)
    {
        var gScore = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var fScore = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var previous = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var openSet = new PriorityQueue<string, double>();

        foreach (var node in _adjacencyList.Keys)
        {
            gScore[node] = double.PositiveInfinity;
            fScore[node] = double.PositiveInfinity;
            previous[node] = null;
        }

        gScore[start] = 0;
        fScore[start] = Heuristic(start, target);
        openSet.Enqueue(start, fScore[start]);

        while (openSet.Count > 0)
        {
            var current = openSet.Dequeue();
            if (current.Equals(target, StringComparison.OrdinalIgnoreCase)) break;
            if (!_adjacencyList.ContainsKey(current)) continue;

            foreach (var edge in _adjacencyList[current])
            {
                if (edge.IsBlocked) continue;

                var tentativeG = gScore[current] + edge.Weight;
                if (tentativeG < gScore[edge.Target])
                {
                    previous[edge.Target] = current;
                    gScore[edge.Target] = tentativeG;
                    fScore[edge.Target] = tentativeG + Heuristic(edge.Target, target);
                    openSet.Enqueue(edge.Target, fScore[edge.Target]);
                }
            }
        }

        if (double.IsPositiveInfinity(gScore[target])) return null;
        var path = ReconstructPath(previous, target);
        return new RouteResponse(path, gScore[target], "A* Search (Heuristic Shortest Path)", "Optimized path using Euclidean spatial heuristics.");
    }

    private double Heuristic(string nodeA, string nodeB)
    {
        if (_nodeMetadata.TryGetValue(nodeA, out var a) && _nodeMetadata.TryGetValue(nodeB, out var b))
        {
            // Spatial Euclidean distance normalized to meter scale
            return Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2)) * 0.1;
        }
        return 0;
    }

    // --- 3. BREADTH-FIRST SEARCH (BFS) ---
    private RouteResponse? RunBFS(string start, string target)
    {
        var queue = new Queue<string>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var previous = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

        queue.Enqueue(start);
        visited.Add(start);
        previous[start] = null;

        bool found = false;
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (current.Equals(target, StringComparison.OrdinalIgnoreCase)) { found = true; break; }

            foreach (var edge in _adjacencyList[current])
            {
                if (edge.IsBlocked) continue;
                if (!visited.Contains(edge.Target))
                {
                    visited.Add(edge.Target);
                    previous[edge.Target] = current;
                    queue.Enqueue(edge.Target);
                }
            }
        }

        if (!found) return null;
        var path = ReconstructPath(previous, target);
        return new RouteResponse(path, CalculatePathDistance(path), "BFS (Fewest Turn Hops)", "Route with minimal junction stops.");
    }

    // --- 4. DEPTH-FIRST SEARCH (DFS) ---
    private RouteResponse? RunDFS(string start, string target)
    {
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var path = new List<string>();

        if (DFSUtil(start, target, visited, path))
        {
            return new RouteResponse(path, CalculatePathDistance(path), "DFS (Topological Exploration)", "Traversed path discovered.");
        }
        return null;
    }

    private bool DFSUtil(string current, string target, HashSet<string> visited, List<string> path)
    {
        visited.Add(current);
        path.Add(current);
        if (current.Equals(target, StringComparison.OrdinalIgnoreCase)) return true;

        foreach (var edge in _adjacencyList[current])
        {
            if (edge.IsBlocked) continue;
            if (!visited.Contains(edge.Target))
            {
                if (DFSUtil(edge.Target, target, visited, path)) return true;
            }
        }
        path.RemoveAt(path.Count - 1);
        return false;
    }

    private List<string> ReconstructPath(Dictionary<string, string?> previous, string target)
    {
        var path = new List<string>();
        string? curr = target;
        while (curr != null)
        {
            path.Insert(0, curr);
            previous.TryGetValue(curr, out curr);
        }
        return path;
    }

    private double CalculatePathDistance(List<string> path)
    {
        double distance = 0;
        for (int i = 0; i < path.Count - 1; i++)
        {
            var edge = _adjacencyList[path[i]].FirstOrDefault(e => e.Target.Equals(path[i + 1], StringComparison.OrdinalIgnoreCase));
            if (edge != null) distance += edge.Weight;
        }
        return distance;
    }
}