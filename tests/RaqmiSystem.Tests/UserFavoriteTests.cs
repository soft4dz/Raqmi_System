using RaqmiSystem.Domain.Identity;

namespace RaqmiSystem.Tests;

/// <summary>
/// Les règles de « Mes favoris » que le domaine tient seul : forme des identifiants, limite, et
/// l'arrangement qui garde à leur place les favoris masqués (droit retiré).
/// </summary>
public sealed class UserFavoriteTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 9, 0, 0, TimeSpan.Zero);

    // H est masqué (le compte a perdu le droit), les autres sont visibles.
    private static bool Visible(string screenId) => screenId != "H";

    [Fact]
    public void Un_favori_vise_un_ecran_et_une_position_valides()
    {
        var favorite = new UserFavorite(Guid.NewGuid(), "  01.compte.securite.ma-securite ", 0, Now);

        Assert.Equal("01.compte.securite.ma-securite", favorite.ScreenId);
        Assert.Equal(0, favorite.Position);

        favorite.MoveTo(3);
        Assert.Equal(3, favorite.Position);

        Assert.Throws<ArgumentException>(() => new UserFavorite(Guid.Empty, "A", 0, Now));
        Assert.Throws<ArgumentException>(() => new UserFavorite(Guid.NewGuid(), " ", 0, Now));
        Assert.Throws<ArgumentException>(() => new UserFavorite(Guid.NewGuid(), new string('x', UserFavorite.ScreenIdMaxLength + 1), 0, Now));
        Assert.Throws<ArgumentOutOfRangeException>(() => favorite.MoveTo(-1));
    }

    [Theory]
    [InlineData("B,A", "B,H,A")]
    [InlineData("B", "B,H")]
    [InlineData("B,A,C", "B,H,A,C")]
    [InlineData("", "H")]
    [InlineData("A,B", "A,H,B")]
    public void Les_favoris_masques_gardent_leur_rang(string requested, string expected)
    {
        var arranged = UserFavorite.Arrange(["A", "H", "B"], Split(requested), Visible);

        Assert.Equal(Split(expected), arranged);
    }

    [Fact]
    public void Sans_favori_masque_la_liste_est_celle_demandee()
    {
        Assert.Equal(["C", "A"], UserFavorite.Arrange(["A", "B"], [" C ", "A"], Visible));
        Assert.Equal(["A"], UserFavorite.Arrange([], ["A"], Visible));
    }

    [Fact]
    public void Un_doublon_ou_un_identifiant_vide_est_refuse()
    {
        var duplicate = Assert.Throws<ArgumentException>(() => UserFavorite.Arrange([], ["A", " A "], Visible));
        Assert.StartsWith("Un même écran ne peut figurer qu'une fois", duplicate.Message);

        Assert.Throws<ArgumentException>(() => UserFavorite.Arrange([], ["A", ""], Visible));
    }

    [Fact]
    public void La_limite_porte_sur_les_favoris_visibles()
    {
        var twenty = Enumerable.Range(1, UserFavorite.MaxVisible).Select(index => $"S{index}").ToList();

        // Vingt visibles plus un masqué : accepté, le masqué ne compte pas dans la limite.
        Assert.Equal(UserFavorite.MaxVisible + 1, UserFavorite.Arrange(["H"], twenty, Visible).Count);

        var tooMany = Assert.Throws<ArgumentException>(() => UserFavorite.Arrange([], [.. twenty, "S21"], Visible));
        Assert.StartsWith($"Vous avez droit à {UserFavorite.MaxVisible} favoris au plus", tooMany.Message);
    }

    private static string[] Split(string value) =>
        value.Length == 0 ? [] : value.Split(',');
}
