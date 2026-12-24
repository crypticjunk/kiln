// SPDX-License-Identifier: MIT
// A stage of Kiln's own on one of the game's programs, for what a seat changes (since 0.2.0-dev.33.31): put in the first
// time somebody is seated, from the tick thread, and kept. Where it can't be, the game stays as it is and kiln.log says so
// once.
namespace Kiln;

/// <param name="program">The game program.</param>
/// <param name="world">The world whose run of it gets the stage.</param>
/// <param name="stages">Reads what the stage needs from the running game and returns what adds it, or null.</param>
/// <param name="without">What the player sees where there is no stage, for the log.</param>
internal sealed class SeatStages(string program, WorldKind world, Func<Action<ProgramWrap>?> stages, string without)
{
    // A world that is still being made has no programs for the first steps.
    private const int Tries = 600;
    private readonly Lock _lock = new();
    private IDisposable? _tick;
    private int _generation, _tried;
    private volatile bool _done;

    /// <summary>Any thread: the stage goes in at the next step, unless it is in or can't be.</summary>
    internal void Want()
    {
        if (_done) return;
        lock (_lock)
        {
            if (_tick is not null && _generation == ServiceTick.Generation) return;
            _generation = ServiceTick.Generation;
            _tick = ServiceTick.Add($"kiln rides {program}", Put);
        }
    }

    private void Put(in TickInfo tick)
    {
        if (!_done) Try();
        if (!_done) return;
        lock (_lock)
        {
            _tick?.Dispose();
            _tick = null;
        }
    }

    private void Try()
    {
        var previous = ModContext.CurrentMod;
        ModContext.CurrentMod = null;  // Kiln's own: no mod's unload takes the stage along
        try
        {
            if (stages() is not { } add) Off("the game's data there isn't the one Kiln knows");
            else if (Systems.Wrap(program, new WrapOptions { World = world }) is var made && made is { Ok: true, Wrap: { } wrap })
            {
                _done = true;
                wrap.Disabled += e => Off($"{e.Stage}: {e.Reason}");
                add(wrap);
            }
            else if (++_tried >= Tries) Off(made.Reason ?? "no such program");
        }
        catch (Exception e) when (e is KilnUnavailableException or ArgumentException or InvalidOperationException) { Off(e.Message); }
        finally { ModContext.CurrentMod = previous; }
    }

    private void Off(string why)
    {
        _done = true;
        Backend.Current.Log(0, LogLevel.Warn, $"kiln rides: {without}: {program}: {why}");
    }
}
