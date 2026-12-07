using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Sanctuary.Api.Game;

namespace Sanctuary.Tests.Integration;

[Trait("Category", "Integration")]
public class MissionApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private async Task<HttpClient> SignedInClientAsync(string twitchUserId)
    {
        var client = factory.CreateClient();
        var signedIn = await SignIn.AsAsync(client, factory, twitchUserId, rememberDevice: false);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", signedIn.SessionToken);
        return client;
    }

    private static async Task<MissionBoardDto> BoardAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<MissionBoardDto>("/sanctuary/missions"))!;

    private static async Task<T> PostOkAsync<T>(HttpClient client, string url)
    {
        var response = await client.PostAsync(url, null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    [Fact]
    public async Task Board_offers_three_dailies_with_reward_ranges()
    {
        var client = await SignedInClientAsync("8001");
        var board = await BoardAsync(client);

        Assert.Equal(3, board.DailiesPerDay);
        Assert.Equal(0, board.DailiesUsed);
        Assert.Equal(3, board.Dailies.Count);
        Assert.All(board.Dailies, d => Assert.Equal("available", d.Status));
        Assert.All(board.Dailies, d => Assert.NotEmpty(d.Mission.OwnerRewards));
        Assert.All(board.Dailies, d => Assert.NotEmpty(d.Mission.RunnerRewards));
        Assert.InRange(board.SecondsUntilReset, 1, 24 * 3600);
        Assert.Equal(16, board.GuardianPower);
        Assert.False(board.GuardianBusy);
    }

    [Fact]
    public async Task Daily_runs_in_real_time_then_pays_out_once()
    {
        var client = await SignedInClientAsync("8002");
        var mission = (await BoardAsync(client)).Dailies[0].Mission;

        var started = await PostOkAsync<StartMissionResponse>(client, $"/sanctuary/missions/daily/{mission.Id}/start");
        var running = started.Board.Dailies.Single(d => d.Mission.Id == mission.Id);
        Assert.Equal("running", running.Status);
        Assert.Equal(mission.DurationSeconds, running.SecondsRemaining);
        Assert.True(started.Board.GuardianBusy);
        Assert.Equal(1, started.Board.DailiesUsed);

        var early = await client.PostAsync($"/sanctuary/missions/runs/{started.RunId}/claim", null);
        Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);
        Assert.Equal("not_finished", (await early.Content.ReadFromJsonAsync<GameErrorResponse>())!.Code);

        factory.Clock.Advance(TimeSpan.FromSeconds(mission.DurationSeconds));
        Assert.Equal("ready", (await BoardAsync(client)).Dailies.Single(d => d.Mission.Id == mission.Id).Status);

        var claimed = await PostOkAsync<ClaimResponse>(client, $"/sanctuary/missions/runs/{started.RunId}/claim");
        Assert.True(claimed.RunnerRewards.GearParts > 0);
        Assert.True(claimed.RunnerRewards.Coins > 0);
        Assert.Equal("claimed", claimed.Board.Dailies.Single(d => d.Mission.Id == mission.Id).Status);
        Assert.False(claimed.Board.GuardianBusy);

        // animals from a rescue show up in the sanctuary waiting list
        var sanctuary = (await client.GetFromJsonAsync<SanctuaryDto>("/sanctuary"))!;
        Assert.Equal(claimed.Animals.Count, sanctuary.Animals.Count(a => a.Status == "waiting"));

        var again = await client.PostAsync($"/sanctuary/missions/runs/{started.RunId}/claim", null);
        Assert.Equal("already_claimed", (await again.Content.ReadFromJsonAsync<GameErrorResponse>())!.Code);
    }

    [Fact]
    public async Task Guardian_cannot_run_two_missions_at_once()
    {
        var client = await SignedInClientAsync("8003");
        var board = await BoardAsync(client);
        await PostOkAsync<StartMissionResponse>(client, $"/sanctuary/missions/daily/{board.Dailies[0].Mission.Id}/start");

        var second = await client.PostAsync($"/sanctuary/missions/daily/{board.Dailies[1].Mission.Id}/start", null);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal("guardian_busy", (await second.Content.ReadFromJsonAsync<GameErrorResponse>())!.Code);
    }

    [Fact]
    public async Task Missions_not_offered_today_are_refused()
    {
        var client = await SignedInClientAsync("8004");
        var response = await client.PostAsync("/sanctuary/missions/daily/mountain-rescue/start", null);
        Assert.Equal("not_offered", (await response.Content.ReadFromJsonAsync<GameErrorResponse>())!.Code);
    }

    [Fact]
    public async Task Another_players_run_cannot_be_claimed()
    {
        var alice = await SignedInClientAsync("8005");
        var bob = await SignedInClientAsync("8006");
        var mission = (await BoardAsync(alice)).Dailies[0].Mission;
        var started = await PostOkAsync<StartMissionResponse>(alice, $"/sanctuary/missions/daily/{mission.Id}/start");

        var response = await bob.PostAsync($"/sanctuary/missions/runs/{started.RunId}/claim", null);
        Assert.Equal("unknown_run", (await response.Content.ReadFromJsonAsync<GameErrorResponse>())!.Code);
    }
}
