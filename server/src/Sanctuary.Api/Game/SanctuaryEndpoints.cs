using System.Security.Claims;
using Sanctuary.Api.Auth;
using Sanctuary.Domain;
using Sanctuary.Domain.Content;
using Sanctuary.Domain.Economy;

namespace Sanctuary.Api.Game;

public static class SanctuaryEndpoints
{
    public static void MapSanctuaryEndpoints(this IEndpointRouteBuilder app, bool includeDevTools)
    {
        var group = app.MapGroup("/sanctuary")
            .RequireAuthorization()
            .AddEndpointFilter(GameRuleErrors);

        group.MapGet("", async (ClaimsPrincipal user, SanctuaryService service, GameContent content, CancellationToken ct) =>
        {
            var sanctuary = await service.LoadAsync(PlayerId(user), ct);
            return Results.Ok(SanctuaryDto.From(sanctuary, content, service.Now));
        });

        group.MapPost("/buildings/{buildingId}/upgrade", (string buildingId, ClaimsPrincipal user, SanctuaryService service, GameContent content, CancellationToken ct) =>
            Act(user, service, content, (s, now) => { s.StartUpgrade(buildingId, now); return null; }, ct));

        group.MapPost("/animals/{animalId:guid}/admit", (Guid animalId, ClaimsPrincipal user, SanctuaryService service, GameContent content, CancellationToken ct) =>
            Act(user, service, content, (s, now) => { s.Admit(animalId, now); return null; }, ct));

        group.MapPost("/animals/{animalId:guid}/release", (Guid animalId, ClaimsPrincipal user, SanctuaryService service, GameContent content, CancellationToken ct) =>
            Act(user, service, content, (s, now) => s.Release(animalId, now), ct));

        group.MapPost("/animals/{animalId:guid}/keep", (Guid animalId, KeepRequest? body, ClaimsPrincipal user, SanctuaryService service, GameContent content, CancellationToken ct) =>
            Act(user, service, content, (s, now) => s.Keep(animalId, body?.SwapOutAnimalId, now), ct));

        group.MapPost("/gear/{itemId:guid}/equip", (Guid itemId, ClaimsPrincipal user, SanctuaryService service, GameContent content, CancellationToken ct) =>
            Act(user, service, content, (s, _) => { s.Guardian.Equip(itemId); return null; }, ct));

        group.MapPost("/gear/{itemId:guid}/unequip", (Guid itemId, ClaimsPrincipal user, SanctuaryService service, GameContent content, CancellationToken ct) =>
            Act(user, service, content, (s, _) => { s.Guardian.Unequip(itemId); return null; }, ct));

        group.MapPost("/gear/{itemId:guid}/upgrade", (Guid itemId, ClaimsPrincipal user, SanctuaryService service, GameContent content, CancellationToken ct) =>
            Act(user, service, content, (s, _) => { s.Guardian.Upgrade(itemId); return null; }, ct));

        group.MapGet("/missions", async (ClaimsPrincipal user, MissionService missions, SanctuaryService service, GameContent content, CancellationToken ct) =>
        {
            var board = await missions.LoadBoardAsync(PlayerId(user), ct);
            return Results.Ok(MissionDtoMapper.Board(board, content, service.Now));
        });

        group.MapPost("/missions/daily/{missionId}/start", async (string missionId, ClaimsPrincipal user, MissionService missions, SanctuaryService service, GameContent content, CancellationToken ct) =>
        {
            var (board, run) = await missions.StartDailyAsync(PlayerId(user), missionId, ct);
            return Results.Ok(new StartMissionResponse(MissionDtoMapper.Board(board, content, service.Now), run.Id));
        });

        group.MapPost("/missions/runs/{runId:guid}/claim", async (Guid runId, ClaimsPrincipal user, MissionService missions, SanctuaryService service, GameContent content, CancellationToken ct) =>
        {
            var (board, result) = await missions.ClaimAsync(PlayerId(user), runId, ct);
            return Results.Ok(MissionDtoMapper.Claim(board, result, content, service.Now));
        });

        if (includeDevTools)
        {
            // Development only: gives you an item so gear can be tested before missions exist.
            group.MapPost("/dev/gear", async (DevGearRequest body, ClaimsPrincipal user, SanctuaryService service, GameContent content, CancellationToken ct) =>
            {
                var sanctuary = await service.LoadAsync(PlayerId(user), ct);
                service.AddGear(sanctuary, body.GearId);
                await service.SaveAsync(sanctuary, ct);
                return Results.Ok(SanctuaryDto.From(sanctuary, content, service.Now));
            });

            // Development only: puts a rescued animal on your waiting list so the clinic can be
            // tested before missions exist. Never mapped outside Development.
            group.MapPost("/dev/rescue", async (DevRescueRequest body, ClaimsPrincipal user, SanctuaryService service, GameContent content, CancellationToken ct) =>
            {
                var sanctuary = await service.LoadAsync(PlayerId(user), ct);
                service.AddRescuedAnimal(sanctuary, body.SpeciesId);
                await service.SaveAsync(sanctuary, ct);
                return Results.Ok(SanctuaryDto.From(sanctuary, content, service.Now));
            });
        }
    }

    private static async Task<IResult> Act(
        ClaimsPrincipal user, SanctuaryService service, GameContent content,
        Func<PlayerSanctuary, DateTimeOffset, IReadOnlyDictionary<ResourceType, int>?> action, CancellationToken ct)
    {
        var (sanctuary, reward) = await service.ActAsync(PlayerId(user), action, ct);
        return Results.Ok(new SanctuaryActionResponse(
            SanctuaryDto.From(sanctuary, content, service.Now),
            reward is null ? ResourcesDto.None : ResourcesDto.From(reward)));
    }

    private static Guid PlayerId(ClaimsPrincipal user) =>
        user.GetPlayerId() ?? throw new UnauthorizedAccessException();

    /// <summary>Rule violations become 409 with a code the client can react to.</summary>
    private static async ValueTask<object?> GameRuleErrors(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        try
        {
            return await next(context);
        }
        catch (GameRuleException ex)
        {
            var shortfall = ex is InsufficientResourcesException ire ? ResourcesDto.From(ire.Shortfall) : ResourcesDto.None;
            return Results.Conflict(new GameErrorResponse(ex.Code, ex.Message, shortfall));
        }
        catch (UnauthorizedAccessException)
        {
            return Results.Unauthorized();
        }
    }
}
