using System;
using System.Collections.Generic;

// JSON shapes returned by the Sanctuary API (see server/src/Sanctuary.Api/Game/*Dtos.cs).
// Unity's JsonUtility needs [Serializable] classes with public fields named like the JSON.
namespace Sanctuary.Game
{
    [Serializable]
    public class ResourceAmounts
    {
        public int supplies;
        public int food;
        public int medicine;
        public int coins;
        public int gearParts;

        public bool IsEmpty => supplies == 0 && food == 0 && medicine == 0 && coins == 0 && gearParts == 0;

        public int Get(string name)
        {
            switch (name)
            {
                case "supplies": return supplies;
                case "food": return food;
                case "medicine": return medicine;
                case "coins": return coins;
                case "gearParts": return gearParts;
                default: return 0;
            }
        }
    }

    [Serializable]
    public class BuildingLevel
    {
        public int level;
        public ResourceAmounts cost;
        public int durationSeconds;
        public int requiresHeadquarters;
    }

    [Serializable]
    public class Building
    {
        public string id;
        public string name;
        public string description;
        public int level;
        public int maxLevel;
        public bool upgrading;
        public int upgradeSecondsRemaining;
        public int upgradeTotalSeconds;
        public bool hasNext;
        public BuildingLevel next;
    }

    [Serializable]
    public class Animal
    {
        public string id;
        public string speciesId;
        public string speciesName;
        public string rarity;
        public string name;
        public string status; // waiting, inclinic, companion
        public bool healed;
        public int secondsUntilHealed;
        public ResourceAmounts careCost;
        public ResourceAmounts releaseReward;
    }

    [Serializable]
    public class GearItem
    {
        public string id;
        public string gearId;
        public string name;
        public string slot;
        public string rarity;
        public int level;
        public int maxLevel;
        public int power;
        public bool equipped;
        public bool canUpgrade;
        public ResourceAmounts upgradeCost;
        public int nextPower;
    }

    [Serializable]
    public class Guardian
    {
        public int power;
        public List<GearItem> items = new List<GearItem>();
    }

    [Serializable]
    public class SanctuaryState
    {
        public string serverTime;
        public ResourceAmounts resources;
        public int storageCap;
        public int clinicPens;
        public int pensInUse;
        public int companionSlots;
        public int missionSlots;
        public int headquartersLevel;
        public List<Building> buildings = new List<Building>();
        public List<Animal> animals = new List<Animal>();
        public Guardian guardian;
    }

    [Serializable]
    public class SanctuaryActionResponse
    {
        public SanctuaryState sanctuary;
        public ResourceAmounts reward;
    }

    [Serializable]
    public class KeepRequest
    {
        // JsonUtility can't send null; an empty string means "no swap".
        public string swapOutAnimalId;
    }

    [Serializable]
    public class DevRescueRequest
    {
        public string speciesId;
    }

    [Serializable]
    public class DevGearRequest
    {
        public string gearId;
    }

    [Serializable]
    public class GameError
    {
        public string code;
        public string message;
        public ResourceAmounts shortfall;
    }

    // ---------- Missions ----------

    [Serializable]
    public class RewardRange
    {
        public string resource;
        public int min;
        public int max;
    }

    [Serializable]
    public class DropChance
    {
        public int chancePercent;
        public int rolls;
        public List<string> names = new List<string>();
    }

    [Serializable]
    public class MissionInfo
    {
        public string id;
        public string name;
        public string description;
        public string type; // rescue, tend, gather, defend
        public int durationSeconds;
        public int recommendedPower;
        public List<RewardRange> ownerRewards = new List<RewardRange>();
        public bool hasAnimals;
        public DropChance animals;
        public List<RewardRange> runnerRewards = new List<RewardRange>();
        public bool hasGear;
        public DropChance gear;
    }

    [Serializable]
    public class DailyMission
    {
        public MissionInfo mission;
        public string status; // available, running, ready, claimed
        public bool hasRun;
        public string runId;
        public int secondsRemaining;
        public int totalSeconds;
        public int powerPercent;
    }

    [Serializable]
    public class MissionBoard
    {
        public int dailiesPerDay;
        public int dailiesUsed;
        public int secondsUntilReset;
        public int guardianPower;
        public bool guardianBusy;
        public List<DailyMission> dailies = new List<DailyMission>();
        public ResourceAmounts resources;
    }

    [Serializable]
    public class StartMissionResponse
    {
        public MissionBoard board;
        public string runId;
    }

    [Serializable]
    public class AnimalArrival
    {
        public string id;
        public string speciesId;
        public string speciesName;
        public string name;
    }

    [Serializable]
    public class GearDrop
    {
        public string id;
        public string gearId;
        public string name;
        public string rarity;
    }

    [Serializable]
    public class ClaimResponse
    {
        public MissionBoard board;
        public ResourceAmounts ownerRewards;
        public ResourceAmounts runnerRewards;
        public ResourceAmounts lostToFullStorage;
        public List<AnimalArrival> animals = new List<AnimalArrival>();
        public List<GearDrop> gear = new List<GearDrop>();
    }
}
