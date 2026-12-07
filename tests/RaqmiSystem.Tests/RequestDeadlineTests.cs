using System.Net;
using RaqmiSystem.Application.Common;
using RaqmiSystem.Application.Maintenance;

namespace RaqmiSystem.Tests;

/// <summary>
/// Le delai PAR APPEL du client lourd (RequestDeadline), joue contre un HttpClient reel dont le
/// plafond global est leve et un HttpMessageHandler factice qui fait attendre : ni serveur, ni
/// WPF. Ce que ces tests fixent est ce qui manquait a la sauvegarde declenchee depuis l'ecran :
/// un appel peut attendre plus longtemps que le delai general sans que ce delai soit releve pour
/// tous les autres, et un depassement se lit toujours comme un delai depasse.
/// </summary>
public sealed class RequestDeadlineTests
{
    private static readonly Uri ResourceUri = new("http://api.test/api/v1/maintenance/backups/trigger");

    [Fact]
    public async Task Un_appel_plus_long_que_son_delai_est_abandonne_comme_un_delai_depasse()
    {
        using var httpClient = CreateClient(responseDelay: TimeSpan.FromSeconds(30));

        var exception = await Assert.ThrowsAsync<TaskCanceledException>(() => RequestDeadline.RunAsync(
            TimeSpan.FromMilliseconds(100),
            token => SendAsync(httpClient, token),
            CancellationToken.None));

        // Meme forme que HttpClient.Timeout : les ecrans qui interceptent OperationCanceledException
        // pour annoncer « le serveur n'a pas repondu a temps » restent valables.
        Assert.IsType<TimeoutException>(exception.InnerException);
    }

    [Fact]
    public async Task Un_delai_plus_long_laisse_aboutir_l_appel_lent_sur_le_meme_client()
    {
        // Le meme HttpClient sert un appel court qui depasse son delai ET un appel long qui
        // aboutit : le delai appartient a l'appel, pas au client.
        using var httpClient = CreateClient(responseDelay: TimeSpan.FromMilliseconds(500));

        await Assert.ThrowsAsync<TaskCanceledException>(() => RequestDeadline.RunAsync(
            TimeSpan.FromMilliseconds(50),
            token => SendAsync(httpClient, token),
            CancellationToken.None));

        using var response = await RequestDeadline.RunAsync(
            TimeSpan.FromSeconds(30),
            token => SendAsync(httpClient, token),
            CancellationToken.None);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Une_annulation_de_l_appelant_n_est_pas_presentee_comme_un_delai_depasse()
    {
        using var httpClient = CreateClient(responseDelay: TimeSpan.FromSeconds(30));
        using var caller = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => RequestDeadline.RunAsync(
            TimeSpan.FromMinutes(5),
            token => SendAsync(httpClient, token),
            caller.Token));

        Assert.IsNotType<TimeoutException>(exception.InnerException);
    }

    [Fact]
    public async Task Un_delai_nul_ou_negatif_est_refuse()
    {
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => RequestDeadline.RunAsync(
            TimeSpan.Zero,
            _ => Task.FromResult(0),
            CancellationToken.None));
    }

    [Fact]
    public void Le_poste_attend_la_sauvegarde_au_moins_aussi_longtemps_que_le_serveur_la_laisse_tourner()
    {
        // Le poste qui raccroche avant la fin coupe la requete ; le serveur tue alors pg_dump et
        // supprime le fichier. L'attente du poste doit donc couvrir toute la duree du dump.
        Assert.Equal(TimeSpan.FromMinutes(15), BackupPolicy.DumpTimeout);
        Assert.True(BackupPolicy.TriggerRequestTimeout > BackupPolicy.DumpTimeout);
    }

    /// <summary>
    /// Un HttpClient tel que RaqmiApiClient le configure desormais : plafond global infini, le
    /// delai de chaque appel etant porte par RequestDeadline.
    /// </summary>
    private static HttpClient CreateClient(TimeSpan responseDelay)
    {
        return new HttpClient(new DelayedHandler(responseDelay))
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient httpClient, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, ResourceUri);
        return await httpClient.SendAsync(request, cancellationToken);
    }

    private sealed class DelayedHandler(TimeSpan delay) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            await Task.Delay(delay, cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }
}
