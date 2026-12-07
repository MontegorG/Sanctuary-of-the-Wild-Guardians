using Sanctuary.Domain.Content;

namespace Sanctuary.Tests.Unit;

public class GameContentTests
{
    private static string ContentDir => Path.Combine(AppContext.BaseDirectory, "content");

    [Fact]
    public void Shipped_content_loads_and_validates()
    {
        var content = GameContent.LoadFromDirectory(ContentDir);

        Assert.Contains(GameContent.Headquarters, content.Buildings.Keys);
        Assert.NotEmpty(content.Species);
        Assert.NotEmpty(content.Gear);
        foreach (var type in Enum.GetValues<MissionType>())
        {
            Assert.Contains(content.Missions.Values, m => m.Type == type);
        }
    }

    [Fact]
    public void Resource_and_enum_names_parse_from_camel_case()
    {
        var content = GameContent.LoadFromDirectory(ContentDir);

        Assert.Equal(150, content.Rules.Starter.Resources[ResourceType.Supplies]);
        Assert.Equal(20, content.Rules.Starter.Resources[ResourceType.GearParts]);
        Assert.Equal(GearSlot.Tool, content.Gear["walking-staff"].Slot);
        Assert.Equal(Rarity.Epic, content.Gear["antler-crown"].Rarity);
        Assert.Contains(ResourceType.Medicine, content.Rules.CappedResources);
    }

    [Fact]
    public void Gear_power_grows_per_level()
    {
        var gear = new GearDef { Id = "g", BasePower = 4, PowerPerLevel = 2 };
        Assert.Equal(4, gear.PowerAt(1));
        Assert.Equal(10, gear.PowerAt(4));
    }

    [Fact]
    public void Unknown_species_in_a_drop_table_is_rejected()
    {
        var missions = new[]
        {
            new MissionDef
            {
                Id = "m", DurationSeconds = 60,
                OwnerRewards = new OwnerRewards { Animals = new DropTable { Entries = [new WeightedDrop { Id = "dragon" }] } },
            },
        };

        var ex = Assert.Throws<ContentException>(() => Build(missions: missions));
        Assert.Contains("unknown species 'dragon'", ex.Message);
    }

    [Fact]
    public void Duplicate_ids_are_rejected()
    {
        var ex = Assert.Throws<ContentException>(() => Build(species: [Fox(), Fox()]));
        Assert.Contains("Duplicate species id 'fox'", ex.Message);
    }

    [Fact]
    public void Headquarters_is_required()
    {
        var ex = Assert.Throws<ContentException>(() => Build(buildings: [Building("clinic")]));
        Assert.Contains("headquarters", ex.Message);
    }

    [Fact]
    public void Building_levels_must_be_in_order()
    {
        var hq = new BuildingDef
        {
            Id = GameContent.Headquarters,
            Levels = [new BuildingLevelDef { Level = 1 }, new BuildingLevelDef { Level = 3 }],
        };
        var ex = Assert.Throws<ContentException>(() => Build(buildings: [hq]));
        Assert.Contains("in order", ex.Message);
    }

    [Fact]
    public void Missing_content_file_is_reported()
    {
        var empty = Directory.CreateTempSubdirectory("sanctuary-content-").FullName;
        try
        {
            var ex = Assert.Throws<ContentException>(() => GameContent.LoadFromDirectory(empty));
            Assert.Contains("Missing content file", ex.Message);
        }
        finally
        {
            Directory.Delete(empty, recursive: true);
        }
    }

    // --- helpers -------------------------------------------------------------

    internal static BuildingDef Building(string id, int levels = 1) => new()
    {
        Id = id,
        Levels = Enumerable.Range(1, levels).Select(l => new BuildingLevelDef { Level = l }).ToList(),
    };

    private static SpeciesDef Fox() => new() { Id = "fox", RehabMinutes = 10, Names = ["Ember"] };

    private static GameRules ValidRules() => new()
    {
        DailySolo = new DailySoloRules { MissionsPerDay = 0 },
        GearUpgrades = new GearUpgradeRules
        {
            RarityMultiplier = Enum.GetValues<Rarity>().ToDictionary(r => r, _ => 1),
        },
    };

    private static GameContent Build(
        BuildingDef[]? buildings = null,
        SpeciesDef[]? species = null,
        MissionDef[]? missions = null,
        GearDef[]? gear = null) =>
        GameContent.Create(
            buildings ?? [Building(GameContent.Headquarters)],
            species ?? [Fox()],
            missions ?? [],
            gear ?? [],
            ValidRules());
}
