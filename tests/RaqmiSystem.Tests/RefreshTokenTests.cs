using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Tests;

public sealed class RefreshTokenTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 1, 1, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public void IsActive_is_true_for_a_token_that_has_not_expired_or_been_revoked()
    {
        var token = new RefreshToken(Guid.NewGuid(), "hash-value", BaseTime.AddDays(14), BaseTime);

        Assert.True(token.IsActive(BaseTime.AddDays(1)));
    }

    [Fact]
    public void IsActive_is_false_once_the_token_has_expired()
    {
        var token = new RefreshToken(Guid.NewGuid(), "hash-value", BaseTime.AddDays(14), BaseTime);

        Assert.False(token.IsActive(BaseTime.AddDays(15)));
    }

    [Fact]
    public void IsActive_is_false_after_the_token_has_been_revoked()
    {
        var token = new RefreshToken(Guid.NewGuid(), "hash-value", BaseTime.AddDays(14), BaseTime);

        token.Revoke(BaseTime.AddHours(1));

        Assert.False(token.IsActive(BaseTime.AddHours(2)));
    }

    [Fact]
    public void IsActive_is_true_just_before_expiry_and_false_at_and_after_expiry()
    {
        var expiresAt = BaseTime.AddDays(14);
        var token = new RefreshToken(Guid.NewGuid(), "hash-value", expiresAt, BaseTime);

        Assert.True(token.IsActive(expiresAt.AddMilliseconds(-1)));
        Assert.False(token.IsActive(expiresAt));
        Assert.False(token.IsActive(expiresAt.AddMilliseconds(1)));
    }

    [Fact]
    public void Une_connexion_ouvre_une_session_qui_commence_a_l_emission_du_jeton()
    {
        var stationKey = Guid.NewGuid();
        var token = new RefreshToken(
            Guid.NewGuid(), "hash-value", BaseTime.AddDays(14), BaseTime, stationKey, " POSTE-A ", "1.4.0", "10.0.0.5");

        Assert.NotEqual(Guid.Empty, token.SessionId);
        Assert.NotEqual(token.Id, token.SessionId);
        Assert.Equal(BaseTime, token.SessionStartedAt);
        Assert.Equal(stationKey, token.StationKey);
        Assert.Equal("POSTE-A", token.StationLabel);
        Assert.Equal("1.4.0", token.ClientVersion);
        Assert.Equal("10.0.0.5", token.IpAddress);
    }

    [Fact]
    public void La_rotation_garde_la_session_le_poste_et_son_debut()
    {
        var first = new RefreshToken(
            Guid.NewGuid(), "hash-1", BaseTime.AddDays(14), BaseTime, Guid.NewGuid(), "POSTE-A", "1.4.0", "10.0.0.5");

        var renewedAt = BaseTime.AddHours(1);
        var next = first.Rotate("hash-2", renewedAt.AddDays(14), renewedAt, "10.0.0.9");

        Assert.NotEqual(first.Id, next.Id);
        Assert.Equal(first.UserId, next.UserId);
        Assert.Equal(first.SessionId, next.SessionId);
        Assert.Equal(BaseTime, next.SessionStartedAt);
        Assert.Equal(renewedAt, next.CreatedAt);
        Assert.Equal(first.StationKey, next.StationKey);
        Assert.Equal("POSTE-A", next.StationLabel);
        Assert.Equal("1.4.0", next.ClientVersion);
        Assert.Equal("10.0.0.9", next.IpAddress);

        // Une adresse inconnue au renouvellement garde la precedente au lieu de l'effacer.
        Assert.Equal("10.0.0.9", next.Rotate("hash-3", renewedAt.AddDays(15), renewedAt.AddHours(1), null).IpAddress);
    }

    [Fact]
    public void Les_donnees_declarees_par_le_poste_sont_bornees_et_jamais_refusees()
    {
        var token = new RefreshToken(
            Guid.NewGuid(),
            "hash-value",
            BaseTime.AddDays(14),
            BaseTime,
            Guid.Empty,
            new string('P', 200),
            "   ",
            new string('9', 100));

        Assert.Null(token.StationKey);
        Assert.Equal(RefreshToken.StationLabelMaxLength, token.StationLabel!.Length);
        Assert.Null(token.ClientVersion);
        Assert.Equal(RefreshToken.IpAddressMaxLength, token.IpAddress!.Length);
    }
}
