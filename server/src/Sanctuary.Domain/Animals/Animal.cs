using Sanctuary.Domain.Content;
using Sanctuary.Domain.Economy;

namespace Sanctuary.Domain.Animals;

public enum AnimalStatus
{
    /// <summary>Rescued, waiting for a free clinic pen.</summary>
    Waiting,
    /// <summary>In a clinic pen: healing until HealedAt, then ready to release (still using the pen).</summary>
    InClinic,
    /// <summary>Kept in the Companion Grove. Cosmetic only.</summary>
    Companion,
    /// <summary>Returned to the wild. Kept as history.</summary>
    Released,
}

/// <summary>A rescued animal. Lives in one player's sanctuary.</summary>
public sealed class Animal
{
    public Guid Id { get; set; }
    public Guid OwnerPlayerId { get; set; }
    public string SpeciesId { get; set; } = "";
    public string Name { get; set; } = "";
    public AnimalStatus Status { get; private set; }
    public DateTimeOffset RescuedAt { get; set; }
    public DateTimeOffset? AdmittedAt { get; private set; }
    public DateTimeOffset? HealedAt { get; private set; }
    public DateTimeOffset? ReleasedAt { get; private set; }

    public bool IsHealed(DateTimeOffset now) =>
        Status == AnimalStatus.Companion || (Status == AnimalStatus.InClinic && HealedAt <= now);

    public static Animal Rescue(Guid ownerPlayerId, SpeciesDef species, Random random, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        OwnerPlayerId = ownerPlayerId,
        SpeciesId = species.Id,
        Name = species.Names[random.Next(species.Names.Count)],
        Status = AnimalStatus.Waiting,
        RescuedAt = now,
    };

    /// <summary>Moves a waiting animal into a clinic pen, paying its care cost.</summary>
    public void Admit(SpeciesDef species, Wallet wallet, int rehabSpeedPercent, DateTimeOffset now)
    {
        if (Status != AnimalStatus.Waiting) throw new GameRuleException("not_waiting", $"{Name} isn't waiting for a pen.");
        wallet.Spend(species.CareCost);
        Status = AnimalStatus.InClinic;
        AdmittedAt = now;
        HealedAt = now + GameTimer.WithSpeedBonus(TimeSpan.FromMinutes(species.RehabMinutes), rehabSpeedPercent);
    }

    /// <summary>Returns a healed animal (from a pen or the grove) to the wild.</summary>
    public void Release(DateTimeOffset now)
    {
        if (!IsHealed(now)) throw new GameRuleException("not_healed", $"{Name} hasn't finished healing yet.");
        Status = AnimalStatus.Released;
        ReleasedAt = now;
    }

    /// <summary>Moves a healed animal from its pen into the Companion Grove.</summary>
    public void Keep(DateTimeOffset now)
    {
        if (Status != AnimalStatus.InClinic || !IsHealed(now))
        {
            throw new GameRuleException("not_healed", $"Only a healed animal in the clinic can be kept.");
        }
        Status = AnimalStatus.Companion;
    }
}
