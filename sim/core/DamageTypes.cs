namespace Rts.Sim.Core;

/// <summary>Weapon damage type — resolves against target ArmorClass (counter matrix lives
/// in sim/combat/DamageMatrix.cs). Values are the content/units schema v2 enums (content/CONTEXT.md).</summary>
public enum DamageType
{
    SmallArms,
    Autocannon,
    Ap,
    Explosive,
    Missile,
    Energy,
    NavalGun,
    Torpedo,
}

/// <summary>Target armor class — content schema v2 `armor` field.</summary>
public enum ArmorClass
{
    Infantry,
    Light,
    Heavy,
    Air,
    Structure,
    LightNaval,
    HeavyNaval,
    Submerged,
}

/// <summary>Movement domain of a unit (T25) — which map tiles it may occupy.
/// Content schema v2 `domain` field; absent = Land (see content/CONTEXT.md).</summary>
public enum MovementDomain
{
    /// <summary>Land and bridge tiles only.</summary>
    Land,
    /// <summary>Water and bridge tiles (a ship passes under a bridge).</summary>
    Naval,
    /// <summary>Any in-bounds tile; ignores terrain and buildings.</summary>
    Air,
    /// <summary>Land, bridge and water (hovers ashore and at sea).</summary>
    Hover,
    /// <summary>Land, bridge and water (walks ashore; beach landings).</summary>
    Amphibious,
}

/// <summary>Which target categories a weapon can engage at all (content `weapon.targets`, T25).
/// Separate from the counter matrix: this is engagement eligibility, not a multiplier.</summary>
[Flags]
public enum TargetMask
{
    None = 0,
    Ground = 1,
    Sea = 2,
    Air = 4,
    All = Ground | Sea | Air,
}

/// <summary>Domain helpers shared by navigation and combat (T25).</summary>
public static class Domains
{
    /// <summary>The engagement category a movement domain presents to enemy weapons:
    /// naval is sea, air is air, everything that touches the ground is ground.</summary>
    public static TargetMask CategoryOf(MovementDomain domain) => domain switch
    {
        MovementDomain.Naval => TargetMask.Sea,
        MovementDomain.Air => TargetMask.Air,
        _ => TargetMask.Ground,
    };

    /// <summary>Content `domain` string to enum; unknown names fail loudly like faction.</summary>
    public static MovementDomain ParseDomain(string? name) => name switch
    {
        null or "" => MovementDomain.Land,
        "land" => MovementDomain.Land,
        "naval" => MovementDomain.Naval,
        "air" => MovementDomain.Air,
        "hover" => MovementDomain.Hover,
        "amphibious" => MovementDomain.Amphibious,
        _ => throw new InvalidDataException($"unknown domain '{name}'"),
    };

    /// <summary>Content `weapon.targets` strings to a mask; absent list = engage everything
    /// (pre-T25 files kept their behaviour until authored).</summary>
    public static TargetMask ParseTargets(IEnumerable<string>? names)
    {
        if (names == null) return TargetMask.All;
        var mask = TargetMask.None;
        foreach (var n in names)
            mask |= n switch
            {
                "ground" => TargetMask.Ground,
                "sea" => TargetMask.Sea,
                "air" => TargetMask.Air,
                _ => throw new InvalidDataException($"unknown target '{n}'"),
            };
        return mask;
    }
}
