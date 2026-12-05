namespace DesktopHookService.UI.Mascot;

// The scene constructs these objects once. The frame loop only indexes the fixed pool.
internal sealed class MascotObjectPool<T>(int count, Func<int, T> create)
{
    internal T[] Items { get; } = Enumerable.Range(0, count).Select(create).ToArray();
}
