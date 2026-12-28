namespace UtilityFinder.Launcher;

/// <summary>Progress of one transfer: fraction 0..1 and, when known, bytes done / total.</summary>
public readonly record struct Transfer(double Fraction, long? Done = null, long? Total = null, string? Phase = null);

/// <summary>Progress of the current step, as shown in the launcher.</summary>
public readonly record struct StepProgress(string Step, Transfer Transfer);

/// <summary>IProgress that forwards synchronously (the outer progress already marshals to the UI thread).</summary>
public sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
{
    public void Report(T value) => report(value);
}
