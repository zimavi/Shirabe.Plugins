namespace Shirabe.Plugins;

/// <summary>Short ways to work with <see cref="IPermissions"/>.</summary>
public static class PermissionExtensions
{
    /// <summary>Throws <see cref="PermissionDeniedException"/> unless the user allows <paramref name="id"/>.</summary>
    public static void Require(this IPermissions permissions, string id)
    {
        if (!permissions.IsGranted(id)) throw new PermissionDeniedException(id);
    }

    /// <summary>Completes once the user allows <paramref name="id"/> (at once if they already do), or is cancelled.</summary>
    public static async Task WaitForGrantAsync(this IPermissions permissions, string id,
        CancellationToken cancellationToken = default)
    {
        var granted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Check(object? sender, EventArgs e)
        {
            if (permissions.IsGranted(id)) granted.TrySetResult();
        }

        permissions.Changed += Check; // before the first look, so a switch in between is not missed
        try
        {
            Check(null, EventArgs.Empty);
            await using (cancellationToken.Register(() => granted.TrySetCanceled(cancellationToken)))
                await granted.Task.ConfigureAwait(false);
        }
        finally
        {
            permissions.Changed -= Check;
        }
    }
}
