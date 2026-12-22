namespace NOVA.Core.Execution;

/// <summary>
/// Resolves plan step dependencies into a stable topological execution order while
/// preserving declared order among currently available steps.
/// </summary>
internal static class PlanDependencyResolver
{
    /// <summary>
    /// Attempts to produce an execution order. Returns false when the dependency graph
    /// contains a cycle. Each dependency list contains indices of prerequisite steps.
    /// </summary>
    public static bool TryResolve(
        IReadOnlyList<IReadOnlyList<int>> dependencies,
        out IReadOnlyList<int> order)
    {
        ArgumentNullException.ThrowIfNull(dependencies);

        var count = dependencies.Count;
        var indegree = new int[count];
        var dependents = new List<int>[count];
        for (var index = 0; index < count; index++)
        {
            dependents[index] = [];
        }

        for (var index = 0; index < count; index++)
        {
            var prerequisites = dependencies[index] ?? Array.Empty<int>();
            indegree[index] = prerequisites.Count;
            foreach (var prerequisite in prerequisites)
            {
                if (prerequisite < 0 || prerequisite >= count)
                {
                    order = Array.Empty<int>();
                    return false;
                }

                dependents[prerequisite].Add(index);
            }
        }

        var ready = new PriorityQueue<int, int>();
        for (var index = 0; index < count; index++)
        {
            if (indegree[index] == 0)
            {
                ready.Enqueue(index, index);
            }
        }

        var resolved = new List<int>(count);
        while (ready.Count > 0)
        {
            var current = ready.Dequeue();
            resolved.Add(current);
            foreach (var dependent in dependents[current])
            {
                indegree[dependent]--;
                if (indegree[dependent] == 0)
                {
                    ready.Enqueue(dependent, dependent);
                }
            }
        }

        if (resolved.Count != count)
        {
            order = Array.Empty<int>();
            return false;
        }

        order = resolved;
        return true;
    }
}
