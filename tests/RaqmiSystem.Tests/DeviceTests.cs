using RaqmiSystem.Domain.Integrations;

namespace RaqmiSystem.Tests;

/// <summary>
/// Couverture du module 13.5. Le module ne pilote rien : ce qui se teste est donc ce qu'il
/// PROMET — un registre cohérent, une adresse réseau qui a la forme d'une adresse, et un retrait
/// qui n'efface rien.
/// </summary>
public sealed class DeviceTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 12, 14, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// Sans cette garde, « 192.168.1.40 » sans port serait accepté et l'essai échouerait plus tard
    /// avec un message que personne ne saurait relier à la saisie.
    /// </summary>
    [Theory]
    [InlineData("192.168.1.40")]
    [InlineData("192.168.1.40:")]
    [InlineData("192.168.1.40:0")]
    [InlineData("192.168.1.40:70000")]
    [InlineData("192.168.1.40:quatre")]
    public void A_network_device_refuses_an_address_without_a_usable_port(string endpoint)
    {
        var refusal = Assert.Throws<ArgumentException>(() => Declare(DeviceLink.Reseau, endpoint));

        Assert.Contains("hôte:port", refusal.Message);
    }

    [Fact]
    public void A_network_device_accepts_a_host_and_port()
    {
        var device = Declare(DeviceLink.Reseau, "192.168.1.40:4370");

        Assert.Equal("192.168.1.40:4370", device.Endpoint);
        Assert.Equal(DeviceState.Declare, device.State);
    }

    /// <summary>Un port série n'a pas de port réseau : la garde ne s'y applique pas.</summary>
    [Theory]
    [InlineData(DeviceLink.Serie, "COM3")]
    [InlineData(DeviceLink.Usb, "USB001")]
    public void A_local_device_keeps_its_address_as_written(DeviceLink link, string endpoint)
    {
        var device = Declare(link, endpoint);

        Assert.Equal(endpoint, device.Endpoint);
    }

    [Fact]
    public void A_probe_moves_the_state_and_keeps_what_was_answered()
    {
        var device = Declare(DeviceLink.Reseau, "192.168.1.40:4370");

        device.RecordProbe(false, "192.168.1.40:4370 : ConnectionRefused.", Now, "technicien");

        Assert.Equal(DeviceState.Injoignable, device.State);
        Assert.Equal(Now, device.LastProbedAt);
        Assert.Contains("ConnectionRefused", device.LastProbeMessage);

        device.RecordProbe(true, "Connexion acceptée en 12 ms.", Now.AddHours(2), "technicien");

        Assert.Equal(DeviceState.Joignable, device.State);
        Assert.Equal(Now.AddHours(2), device.LastProbedAt);
    }

    /// <summary>
    /// Un matériel ne se supprime pas : sa main courante reste lisible, et c'est souvent elle qu'on
    /// relit — « depuis quand cette serrure posait-elle problème ? » se demande justement après
    /// l'avoir remplacée.
    /// </summary>
    [Fact]
    public void Retiring_a_device_keeps_it_in_the_register_with_its_reason()
    {
        var device = Declare(DeviceLink.Reseau, "192.168.1.40:4370");

        device.Retire("Remplacée par SERR-204-B", Now, "technicien");

        Assert.Equal(DeviceState.Retire, device.State);
        Assert.False(device.IsActive);
        Assert.Equal("Remplacée par SERR-204-B", device.RetirementReason);
        Assert.Equal(Now, device.RetiredAt);
    }

    [Fact]
    public void A_retired_device_refuses_every_change_until_it_is_restored()
    {
        var device = Declare(DeviceLink.Reseau, "192.168.1.40:4370");
        device.Retire("Remplacée", Now, "technicien");

        Assert.Throws<InvalidOperationException>(
            () => device.Amend("Autre", null, null, DeviceLink.Reseau, "10.0.0.1:80", Now, "technicien"));
        Assert.Throws<InvalidOperationException>(() => device.RecordProbe(true, "essai", Now, "technicien"));
        Assert.Throws<InvalidOperationException>(() => device.Retire("encore", Now, "technicien"));

        device.Restore(Now.AddDays(1), "technicien");

        Assert.Equal(DeviceState.Declare, device.State);
        Assert.Null(device.RetirementReason);
        Assert.Null(device.RetiredAt);

        // La remise en service repart d'une ardoise propre : un « joignable » d'avant le
        // remplacement parlerait d'un autre appareil.
        Assert.Null(device.LastProbedAt);
        Assert.Null(device.LastProbeMessage);
    }

    [Fact]
    public void A_device_already_in_service_cannot_be_restored()
    {
        var device = Declare(DeviceLink.Reseau, "192.168.1.40:4370");

        Assert.Throws<InvalidOperationException>(() => device.Restore(Now, "technicien"));
    }

    [Fact]
    public void The_code_and_unit_are_normalised_to_upper_case()
    {
        var device = new Device(
            "serr-204", "htl-01", DeviceKind.Serrure, "Serrure 204", "Vendor", "Chambre 204",
            DeviceLink.Reseau, "192.168.1.40:4370", Now, "technicien");

        Assert.Equal("SERR-204", device.Code);
        Assert.Equal("HTL-01", device.HotelUnitCode);
    }

    /// <summary>La main courante s'ajoute, elle ne se modifie jamais : aucune méthode ne le permet.</summary>
    [Fact]
    public void A_journal_entry_exposes_no_mutation()
    {
        var mutators = typeof(DeviceEvent)
            .GetMethods()
            .Where(method => method.IsPublic && !method.IsStatic)
            .Where(method => method.Name.StartsWith("Set", StringComparison.Ordinal)
                || method.Name is "Amend" or "Update" or "Edit")
            .ToArray();

        Assert.Empty(mutators);

        var setters = typeof(DeviceEvent)
            .GetProperties()
            .Where(property => property.SetMethod is { IsPublic: true })
            .ToArray();

        Assert.Empty(setters);
    }

    private static Device Declare(DeviceLink link, string endpoint) => new(
        "SERR-204", "HTL-01", DeviceKind.Serrure, "Serrure chambre 204", "Onity", "Chambre 204",
        link, endpoint, Now, "technicien");
}
