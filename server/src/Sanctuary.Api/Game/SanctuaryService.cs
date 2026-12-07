using Microsoft.EntityFrameworkCore;
using Sanctuary.Data;
using Sanctuary.Domain;
using Sanctuary.Domain.Animals;
using Sanctuary.Domain.Buildings;
using Sanctuary.Domain.Content;
using Sanctuary.Domain.Economy;
using Sanctuary.Domain.Gear;

namespace Sanctuary.Api.Game;

/// <summary>
/// Loads a player's sanctuary, runs one action on it, and saves. Each action rewrites the
/// wallet row (row version), so two requests racing for the same player can't both succeed:
/// the loser gets <see cref="ConcurrentActionException"/> and the client simply retries.
/// </summary>
public sealed class SanctuaryService(SanctuaryDbContext db, GameContent content, TimeProvider clock)
{
    public DateTimeOffset Now => clock.GetUtcNow();

    /// <summary>Loads (creating on first visit) and settles finished timers.</summary>
    public async Task<PlayerSanctuary> LoadAsync(Guid playerId, CancellationToken ct)
    {
        var sanctuary = await TryLoadAsync(playerId, ct) ?? await CreateAsync(playerId, ct);
        sanctuary.Settle(Now);
        return sanctuary;
    }

    /// <summary>Runs <paramref name="action"/> on the player's sanctuary and saves it atomically.</summary>
    public async Task<(PlayerSanctuary Sanctuary, T Result)> ActAsync<T>(
        Guid playerId, Func<PlayerSanctuary, DateTimeOffset, T> action, CancellationToken ct)
    {
        var sanctuary = await LoadAsync(playerId, ct);
        var result = action(sanctuary, Now);
        await SaveAsync(sanctuary, ct);
        return (sanctuary, result);
    }

    public async Task SaveAsync(PlayerSanctuary sanctuary, CancellationToken ct)
    {
        // Touch the wallet so its row version is checked even when no balance changed.
        db.Entry(sanctuary.Wallet).State = EntityState.Modified;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            throw new ConcurrentActionException();
        }
    }

    /// <summary>Adds a newly rescued animal to the player's waiting list (missions, and dev tools).</summary>
    public Animal AddRescuedAnimal(PlayerSanctuary sanctuary, string speciesId)
    {
        if (!content.Species.TryGetValue(speciesId, out var species))
        {
            throw new GameRuleException("unknown_species", $"There's no species called '{speciesId}'.");
        }
        var animal = Animal.Rescue(sanctuary.PlayerId, species, Random.Shared, Now);
        db.Animals.Add(animal);
        sanctuary.AddAnimal(animal);
        return animal;
    }

    private async Task<PlayerSanctuary?> TryLoadAsync(Guid playerId, CancellationToken ct)
    {
        var wallet = await db.Wallets.FirstOrDefaultAsync(w => w.PlayerId == playerId, ct);
        if (wallet is null) return null;

        var buildings = await db.PlayerBuildings.Where(b => b.PlayerId == playerId).ToListAsync(ct);
        // Buildings added to content after this player started appear at level 1.
        foreach (var id in content.Buildings.Keys.Except(buildings.Select(b => b.BuildingId)))
        {
            var added = PlayerBuilding.Create(playerId, id);
            db.PlayerBuildings.Add(added);
            buildings.Add(added);
        }

        var animals = await db.Animals
            .Where(a => a.OwnerPlayerId == playerId && a.Status != AnimalStatus.Released)
            .OrderBy(a => a.RescuedAt)
            .ToListAsync(ct);

        var gear = await db.GearItems.Where(g => g.PlayerId == playerId).OrderBy(g => g.AcquiredAt).ToListAsync(ct);

        return new PlayerSanctuary(content, wallet, buildings, animals, gear);
    }

    /// <summary>Gives the player a new item (missions, and dev tools).</summary>
    public GearItem AddGear(PlayerSanctuary sanctuary, string gearId)
    {
        var item = GearItem.Create(sanctuary.PlayerId, gearId, Now);
        sanctuary.Guardian.Add(item); // validates the id
        db.GearItems.Add(item);
        return item;
    }

    private async Task<PlayerSanctuary> CreateAsync(Guid playerId, CancellationToken ct)
    {
        var (wallet, buildings) = PlayerSanctuary.NewPlayer(content, playerId);
        var gear = Guardian.StarterGear(content, playerId, Now);
        db.Wallets.Add(wallet);
        db.PlayerBuildings.AddRange(buildings);
        db.GearItems.AddRange(gear);
        try
        {
            await db.SaveChangesAsync(ct);
            return new PlayerSanctuary(content, wallet, buildings, [], gear);
        }
        catch (DbUpdateException)
        {
            // Two first visits raced; the other one created the rows.
            db.ChangeTracker.Clear();
            return await TryLoadAsync(playerId, ct) ?? throw new InvalidOperationException("Sanctuary creation failed.");
        }
    }
}

public sealed class ConcurrentActionException()
    : GameRuleException("try_again", "Something else changed your sanctuary at the same moment. Please try again.");
