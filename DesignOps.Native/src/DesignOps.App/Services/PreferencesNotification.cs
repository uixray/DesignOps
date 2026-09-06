namespace DesignOps.App.Services;

/// <summary>Delivers post-commit notifications without turning an observer failure into a failed save.</summary>
public static class PreferencesNotification
{
    public static async Task<bool> DeliverAsync(Action? observers, Func<Action, Task> dispatch)
    {
        if (observers is null) return true;
        var success = true;
        try
        {
            await dispatch(() =>
            {
                foreach (Action observer in observers.GetInvocationList())
                {
                    try { observer(); }
                    catch (Exception ex) when (IsRecoverable(ex)) { success = false; }
                }
            });
        }
        catch (Exception ex) when (IsRecoverable(ex)) { success = false; }
        return success;
    }

    private static bool IsRecoverable(Exception ex) =>
        ex is not OutOfMemoryException and not StackOverflowException and not AccessViolationException;
}
