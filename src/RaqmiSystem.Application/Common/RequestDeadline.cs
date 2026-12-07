namespace RaqmiSystem.Application.Common;

/// <summary>
/// Delai d'attente PAR APPEL pour un client HTTP dont <c>HttpClient.Timeout</c> est infini.
///
/// <c>HttpClient.Timeout</c> est un plafond commun a toutes les requetes : un jeton d'annulation
/// peut le raccourcir, jamais l'allonger. Un client qui doit attendre trente secondes pour un
/// check-in et dix-sept minutes pour une sauvegarde ne peut donc pas le confier a ce plafond ; il
/// le met a l'infini et borne chaque appel ici, avec le delai qui lui revient.
///
/// Le depassement est leve exactement comme <c>HttpClient</c> le fait depuis .NET 5 : une
/// <see cref="TaskCanceledException"/> dont l'exception interne est une
/// <see cref="TimeoutException"/>. Les ecrans qui interceptent deja
/// <see cref="OperationCanceledException"/> pour annoncer « le serveur n'a pas repondu a temps »
/// continuent donc de fonctionner sans changement. Une annulation demandee par l'APPELANT reste,
/// elle, une annulation ordinaire, sans <see cref="TimeoutException"/> : elle n'est pas un delai
/// depasse et ne doit pas etre affichee comme tel.
/// </summary>
public static class RequestDeadline
{
    /// <summary>
    /// Execute <paramref name="operation"/> avec un jeton annule par l'appelant OU a l'expiration
    /// de <paramref name="timeout"/>, selon ce qui arrive en premier.
    /// <see cref="Timeout.InfiniteTimeSpan"/> = pas de delai (seul le jeton de l'appelant compte).
    /// </summary>
    public static async Task<T> RunAsync<T>(
        TimeSpan timeout,
        Func<CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);

        if (timeout == Timeout.InfiniteTimeSpan)
        {
            return await operation(cancellationToken);
        }

        if (timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout), timeout, "The timeout must be positive or infinite.");
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);

        try
        {
            return await operation(deadline.Token);
        }
        catch (OperationCanceledException ex)
            when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new TaskCanceledException(
                $"The request was canceled due to the configured timeout of {timeout.TotalSeconds:0} seconds elapsing.",
                new TimeoutException(ex.Message, ex));
        }
    }
}
