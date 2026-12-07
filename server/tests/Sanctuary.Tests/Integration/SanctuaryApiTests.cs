using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Sanctuary.Api.Game;

namespace Sanctuary.Tests.Integration;

[Trait("Category", "Integration")]
public class SanctuaryApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private async Task<HttpClient> SignedInClientAsync(string twitchUserId)
    {
        var client = factory.CreateClient();
        var signedIn = await SignIn.AsAsync(client, factory, twitchUserId, rememberDevice: false);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", signedIn.SessionToken);
        return client;
    }

    private static async Task<SanctuaryDto> GetAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<SanctuaryDto>("/sanctuary"))!;

    private static async Task<SanctuaryActionResponse> PostOkAsync(HttpClient client, string url, object? body = null)
    {
        var response = await client.PostAsJsonAsync(url, body);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<SanctuaryActionResponse>())!;
    }

    private static async Task<SanctuaryDto> RescueAsync(HttpClient client, string speciesId)
    {
        var response = await client.PostAsJsonAsync("/sanctuary/dev/rescue", new DevRescueRequest(speciesId));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<SanctuaryDto>())!;
    }

    [Fact]
    public async Task Requires_sign_in()
    {
        var response = await factory.CreateClient().GetAsync("/sanctuary");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task First_visit_creates_a_starter_sanctuary()
    {
        var client = await SignedInClientAsync("7001");
        var s = await GetAsync(client);

        Assert.Equal(150, s.Resources.Supplies);
        Assert.Equal(100, s.Resources.Coins);
        Assert.Equal(1, s.HeadquartersLevel);
        Assert.Equal(3, s.Buildings.Count);
        Assert.All(s.Buildings, b => Assert.Equal(1, b.Level));
        Assert.Empty(s.Animals);

        // a second visit loads the same sanctuary rather than making another
        var again = await GetAsync(client);
        Assert.Equal(150, again.Resources.Supplies);
    }

    [Fact]
    public async Task Building_upgrade_runs_on_the_server_clock()
    {
        var client = await SignedInClientAsync("7002");
        var started = await PostOkAsync(client, "/sanctuary/buildings/headquarters/upgrade");

        var hq = started.Sanctuary.Buildings.Single(b => b.Id == "headquarters");
        Assert.True(hq.Upgrading);
        Assert.Equal(300, hq.UpgradeSecondsRemaining);
        Assert.Equal(50, started.Sanctuary.Resources.Supplies);

        factory.Clock.Advance(TimeSpan.FromSeconds(300));
        var done = await GetAsync(client);
        Assert.Equal(2, done.HeadquartersLevel);
        Assert.False(done.Buildings.Single(b => b.Id == "headquarters").Upgrading);
    }

    [Fact]
    public async Task Rule_violations_return_409_with_a_code()
    {
        var client = await SignedInClientAsync("7003");
        var response = await client.PostAsync("/sanctuary/buildings/clinic/upgrade", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var error = (await response.Content.ReadFromJsonAsync<GameErrorResponse>())!;
        Assert.Equal("requires_headquarters", error.Code);

        var unknown = await client.PostAsync("/sanctuary/buildings/castle/upgrade", null);
        Assert.Equal("unknown_building", (await unknown.Content.ReadFromJsonAsync<GameErrorResponse>())!.Code);
    }

    [Fact]
    public async Task Not_enough_resources_reports_the_shortfall()
    {
        var client = await SignedInClientAsync("7004");
        await PostOkAsync(client, "/sanctuary/buildings/headquarters/upgrade"); // leaves 50 supplies, 50 coins
        var response = await client.PostAsync("/sanctuary/buildings/storehouse/upgrade", null); // 150 supplies, 30 coins

        var error = (await response.Content.ReadFromJsonAsync<GameErrorResponse>())!;
        Assert.Equal("insufficient_resources", error.Code);
        Assert.Equal(100, error.Shortfall.Supplies);
        Assert.Equal(0, error.Shortfall.Coins);
    }

    [Fact]
    public async Task Animal_is_admitted_healed_and_released_for_a_reward()
    {
        var client = await SignedInClientAsync("7005");
        var s = await RescueAsync(client, "fox");
        var fox = Assert.Single(s.Animals);
        Assert.Equal("waiting", fox.Status);

        var admitted = await PostOkAsync(client, $"/sanctuary/animals/{fox.Id}/admit");
        var inPen = admitted.Sanctuary.Animals.Single();
        Assert.Equal("inclinic", inPen.Status);
        Assert.Equal(30 * 60, inPen.SecondsUntilHealed);
        Assert.Equal(1, admitted.Sanctuary.PensInUse);

        var early = await client.PostAsync($"/sanctuary/animals/{fox.Id}/release", null);
        Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);

        factory.Clock.Advance(TimeSpan.FromMinutes(30));
        var released = await PostOkAsync(client, $"/sanctuary/animals/{fox.Id}/release");
        Assert.Equal(40, released.Reward.Coins);
        Assert.Equal(140, released.Sanctuary.Resources.Coins);
        Assert.Empty(released.Sanctuary.Animals);
        Assert.Equal(0, released.Sanctuary.PensInUse);
    }

    [Fact]
    public async Task Healed_animal_can_be_kept_in_the_grove()
    {
        var client = await SignedInClientAsync("7006");
        var owl = (await RescueAsync(client, "owl")).Animals.Single();
        await PostOkAsync(client, $"/sanctuary/animals/{owl.Id}/admit");
        factory.Clock.Advance(TimeSpan.FromMinutes(45));

        var kept = await PostOkAsync(client, $"/sanctuary/animals/{owl.Id}/keep", new KeepRequest(null));
        Assert.Equal("companion", kept.Sanctuary.Animals.Single().Status);
        Assert.Equal(0, kept.Sanctuary.PensInUse);
    }

    [Fact]
    public async Task Players_cannot_touch_each_others_animals()
    {
        var alice = await SignedInClientAsync("7007");
        var bob = await SignedInClientAsync("7008");
        var fox = (await RescueAsync(alice, "fox")).Animals.Single();

        var response = await bob.PostAsync($"/sanctuary/animals/{fox.Id}/admit", null);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("unknown_animal", (await response.Content.ReadFromJsonAsync<GameErrorResponse>())!.Code);
    }

    [Fact]
    public async Task Guardian_starts_with_gear_and_can_equip_and_upgrade()
    {
        var client = await SignedInClientAsync("7010");
        var s = await GetAsync(client);
        Assert.Equal(16, s.Guardian.Power);
        Assert.Equal(5, s.Guardian.Items.Count(i => i.Equipped));

        var response = await client.PostAsJsonAsync("/sanctuary/dev/gear", new DevGearRequest("scout-hood"));
        response.EnsureSuccessStatusCode();
        var hood = (await response.Content.ReadFromJsonAsync<SanctuaryDto>())!.Guardian.Items.Single(i => i.GearId == "scout-hood");
        Assert.False(hood.Equipped);

        var equipped = await PostOkAsync(client, $"/sanctuary/gear/{hood.Id}/equip");
        Assert.Equal(19, equipped.Sanctuary.Guardian.Power);
        Assert.False(equipped.Sanctuary.Guardian.Items.Single(i => i.GearId == "ranger-cap").Equipped);

        var upgraded = await PostOkAsync(client, $"/sanctuary/gear/{hood.Id}/upgrade"); // uncommon: 20 parts, 40 coins
        Assert.Equal(21, upgraded.Sanctuary.Guardian.Power);
        Assert.Equal(0, upgraded.Sanctuary.Resources.GearParts);
        Assert.Equal(60, upgraded.Sanctuary.Resources.Coins);
    }

    [Fact]
    public async Task Racing_requests_cannot_double_spend()
    {
        var client = await SignedInClientAsync("7009");
        await GetAsync(client); // create the sanctuary first
        // Two HQ upgrades at once: at most one may succeed (one costs 100 of the 150 supplies).
        var results = await Task.WhenAll(
            client.PostAsync("/sanctuary/buildings/headquarters/upgrade", null),
            client.PostAsync("/sanctuary/buildings/headquarters/upgrade", null));

        Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK);
        var s = await GetAsync(client);
        Assert.Equal(50, s.Resources.Supplies);
    }
}
