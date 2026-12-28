using Content.Shared._ST14.Camera;
using Robust.Shared.Configuration;

namespace Content.Shared._ST14.CCVar;

[CVarDefs]
public static partial class ST14CVars
{
    /// <summary>
    /// There is no passenger in the war: a character that wants it gets the basic job of its side instead, a new
    /// player starts as a trooper. Off in the tests, their stations hand out passengers
    /// </summary>
    public static readonly CVarDef<bool> NoPassenger =
        CVarDef.Create("st14.no_passenger", true, CVar.SERVER | CVar.REPLICATED);

    //game-wide st14 difficulty cvar
    public static readonly CVarDef<float> DifficultyMultiplier =
        CVarDef.Create("st14.difficulty_multiplier", 1f, CVar.SERVER | CVar.REPLICATED | CVar.ARCHIVE);

    public static readonly CVarDef<string> ClientLanguage =
        // English by default so a fresh install is English whatever the server language is, empty follows the server
        CVarDef.Create("st14.language", "en-US", CVar.ARCHIVE);

    public static readonly CVarDef<string> ServerLanguage =
        CVarDef.Create("st14.server_language", "", CVar.SERVER | CVar.REPLICATED | CVar.ARCHIVE);

    /// <summary>
    /// Main menu backgrounds: supersampled rendering and a smoothed animation clock. Off draws them straight to the screen
    /// </summary>
    public static readonly CVarDef<bool> HubSmooth =
        CVarDef.Create("st14.hub_smooth", true, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// Supersampling factor of the main menu backgrounds, 1 renders at screen resolution
    /// </summary>
    public static readonly CVarDef<float> HubSupersample =
        CVarDef.Create("st14.hub_supersample", 2f, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// Logs frame pacing and on-screen motion of the main menu backgrounds every few seconds
    /// </summary>
    public static readonly CVarDef<bool> HubDebug =
        CVarDef.Create("st14.hub_debug", false, CVar.CLIENTONLY);

    /// <summary>
    /// Forces a lobby theme by id for a preview, for example ST14Arachnids, empty picks it from the selected character.
    /// Lives until the client closes: a saved value would switch the automatic theme off for good
    /// </summary>
    public static readonly CVarDef<string> LobbyTheme =
        CVarDef.Create("st14.lobby_theme_preview", string.Empty, CVar.CLIENTONLY);

    /// <summary>
    /// Supporter perks picked on the support screen, sent to the server on connect. Empty means not picked
    /// </summary>
    public static readonly CVarDef<string> PerkOocColor =
        CVarDef.Create("st14.perk_ooc_color", string.Empty, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<string> PerkGhostColor =
        CVarDef.Create("st14.perk_ghost_color", string.Empty, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<string> PerkWeapon =
        CVarDef.Create("st14.perk_weapon", string.Empty, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<string> PerkNickname =
        CVarDef.Create("st14.perk_nickname", string.Empty, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// Slot of the character the figurine shows, -1 is the one selected at the time
    /// </summary>
    public static readonly CVarDef<int> PerkFigurine =
        CVarDef.Create("st14.perk_figurine", -1, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// Show the main menu hub instead of the lobby after connecting. Integration tests turn it off to get the stock lobby flow
    /// </summary>
    public static readonly CVarDef<bool> HubOnConnect =
        CVarDef.Create("st14.hub_on_connect", true, CVar.CLIENTONLY);

    /// <summary>
    /// How far around the camera the world is loaded, an ST14WorldRangeLevel, set in the graphics options
    /// </summary>
    public static readonly CVarDef<int> WorldRange =
        CVarDef.Create("st14.world_range", (int) ST14WorldRangeLevel.Normal, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// The most the server loads around a player, in tiles from the camera to every side, whatever their options say. Less
    /// takes load off the server and the network
    /// </summary>
    public static readonly CVarDef<float> WorldRangeFurthest =
        CVarDef.Create("st14.world_range_furthest", 34f, CVar.SERVERONLY | CVar.ARCHIVE);

    /// <summary>
    /// Volume of bug footsteps, 0 to 1, set in the audio options
    /// </summary>
    public static readonly CVarDef<float> BugFootstepsVolume =
        CVarDef.Create("st14.bug_footsteps_volume", 1f, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// War planet of the galaxy map the current rounds are fought on, the deaths of the round count in its target sector.
    /// Empty uses the only war planet when there is exactly one
    /// </summary>
    public static readonly CVarDef<string> WarPlanet =
        CVarDef.Create("st14.war_planet", string.Empty, CVar.SERVERONLY | CVar.ARCHIVE);

    /// <summary>
    /// Atmospherics: gas simulation on the grids, breathing and pressure damage. Off on Starborne Troopers servers,
    /// planets need none of it and it costs a lot of server time. Integration tests turn it on for the stock atmos tests
    /// </summary>
    public static readonly CVarDef<bool> Atmospherics =
        CVarDef.Create("st14.atmospherics", false, CVar.SERVERONLY | CVar.ARCHIVE);

    /// <summary>
    /// Rounds are fought on the map of the war's target sector. Off, or with game.map set by hand, the stock map
    /// rotation is used
    /// </summary>
    public static readonly CVarDef<bool> SectorRounds =
        CVarDef.Create("st14.sector_rounds", true, CVar.SERVERONLY | CVar.ARCHIVE);
    /// <summary>
    /// Length of a day on the war planets, in minutes of real time: the planet turns once in this time and the day
    /// and the night sweep over its sectors
    /// </summary>
    public static readonly CVarDef<float> DayLength =
        CVarDef.Create("st14.day_length", 60f, CVar.SERVER | CVar.REPLICATED | CVar.ARCHIVE);

    /// <summary>
    /// Shift of the turn of the planets as a share of a day, 0 to 1. The turn itself runs from the real clock, so every
    /// round, the server and every client see the star in the same place; this only moves it
    /// </summary>
    public static readonly CVarDef<float> DayPhaseOffset =
        CVarDef.Create("st14.day_phase_offset", 0f, CVar.SERVER | CVar.REPLICATED | CVar.ARCHIVE);

    /// <summary>
    /// Weather and natural disasters in sector rounds
    /// </summary>
    public static readonly CVarDef<bool> SectorWeather =
        CVarDef.Create("st14.sector_weather", true, CVar.SERVERONLY | CVar.ARCHIVE);


    /// <summary>
    /// Volume of gunshots, reloads and bullet hits, 0 to 1, set in the audio options
    /// </summary>
    public static readonly CVarDef<float> WeaponsVolume =
        CVarDef.Create("st14.volume_weapons", 1f, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// Volume of explosions and grenades, 0 to 1, set in the audio options
    /// </summary>
    public static readonly CVarDef<float> ExplosionsVolume =
        CVarDef.Create("st14.volume_explosions", 1f, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// Volume of weather and natural disasters, 0 to 1, set in the audio options
    /// </summary>
    public static readonly CVarDef<float> WeatherVolume =
        CVarDef.Create("st14.volume_weather", 1f, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// Volume of trooper voices and shouts, 0 to 1, set in the audio options
    /// </summary>
    public static readonly CVarDef<float> VoicesVolume =
        CVarDef.Create("st14.volume_voices", 1f, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// Volume of bug screams and attacks (their footsteps have their own slider), 0 to 1, set in the audio options
    /// </summary>
    public static readonly CVarDef<float> BugsVolume =
        CVarDef.Create("st14.volume_bugs", 1f, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// Volume of trooper and other footsteps, 0 to 1, set in the audio options
    /// </summary>
    public static readonly CVarDef<float> FootstepsVolume =
        CVarDef.Create("st14.volume_footsteps", 1f, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// Volume of drills, pump jacks and other machines, 0 to 1, set in the audio options
    /// </summary>
    public static readonly CVarDef<float> MachinesVolume =
        CVarDef.Create("st14.volume_machines", 1f, CVar.CLIENTONLY | CVar.ARCHIVE);
}
