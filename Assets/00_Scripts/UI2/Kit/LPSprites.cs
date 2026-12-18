using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// UI 1.0 art catalogue: path constants (relative to <c>Assets/Resources/UI/</c>, no extension) plus the native pixel
/// size and 9-slice border of every PNG. Runtime sprite swaps load art by these paths; the table is what
/// <see cref="LPKit.Sprite"/> uses to rebuild correct borders when a PNG was not imported as a sliced sprite (a "Default"
/// import may also have rescaled an NPOT texture).
/// Borders are (left, bottom, right, top) in NATIVE pixels; <c>Editor/LPSpriteImporter.cs</c> imports the PNGs with them.
/// </summary>
public static class LPSprites
{
    public struct Info
    {
        public int W, H;
        public Vector4 Border; // L, B, R, T native px
        public Info(int w, int h) { W = w; H = h; Border = Vector4.zero; }
        public Info(int w, int h, float l, float b, float r, float t) { W = w; H = h; Border = new Vector4(l, b, r, t); }
        public Vector2 Size => new Vector2(W, H);
    }

    // ---------------------------------------------------------------- boxes
    public const string MainBoard = "boxes/Main_Board";
    public const string ProductsBoard = "boxes/Products_Board";
    public const string Clipboard = "boxes/Clipboard";
    public const string InteractionBox = "boxes/Interaction_Box";
    public const string InteractionArrow = "boxes/Interaction_Arrow";
    public const string ButchBox = "boxes/Butch_Box";

    // ---------------------------------------------------------------- frames (9-slice)
    public const string FrameHoney = "frames/Standard_honey";
    public const string FrameDark = "frames/Standard_dark";
    public const string FrameStretchedHoney = "frames/Stretched_honey";

    // ---------------------------------------------------------------- buttons (plain icons)
    public const string BtnPause = "buttons/Pause";
    public const string BtnPlay = "buttons/Play";
    public const string BtnSettings = "buttons/Settings";
    public const string BtnInfo = "buttons/Info";
    public const string BtnAcceptShip = "buttons/Accept_Ship";
    public const string BtnShipGrey = "buttons/Ship_grey";
    public const string BtnDecline = "buttons/Decline";
    public const string BtnAlert = "buttons/Alert";
    public const string BtnBuildHammer = "buttons/Build_Hammer";

    // ---------------------------------------------------------------- framed buttons (257x257 tiles)
    public const string FramedPause = "buttons_frames/Pause";
    public const string FramedPlay = "buttons_frames/Play";
    public const string FramedPlay2x = "buttons_frames/Play_2x";
    public const string FramedPlay3x = "buttons_frames/Play_3x";
    public const string FramedSettings = "buttons_frames/Settings";
    public const string FramedInfo = "buttons_frames/Info";
    public const string FramedBuildMenu = "buttons_frames/Build_Menu";

    // ---------------------------------------------------------------- building icons (build menu)
    public const string BuildingPen = "buildings/Pen";
    public const string BuildingHarvestry = "buildings/Harvestry";
    public const string BuildingButchery = "buildings/Butchery";
    public const string BuildingConveyor = "buildings/Conveyer"; // file name spelling of the art
    public const string BuildingDispatchery = "buildings/Dispatchery";

    // ---------------------------------------------------------------- resources
    public const string Coin = "resources/Coin";
    public const string Feed = "resources/Feed";
    public const string GrowMax = "resources/GrowMax";
    public const string FreshCut = "resources/Fresh_Cut";
    public const string Mince = "resources/Mince";
    public const string Sausage = "resources/Sausage";
    public const string Steak = "resources/Steak";
    public const string Tranquilizer = "resources/Tranquilizer";

    // ---------------------------------------------------------------- long pig classes (index = PenSimulation.PigClass)
    public const string PigStarved = "longpigs_placeholder/Starved";
    public const string PigLightweight = "longpigs_placeholder/Lightweight";
    public const string PigMidweight = "longpigs_placeholder/Midweight";
    public const string PigFat = "longpigs_placeholder/Fat";
    public const string PigIllInjured = "longpigs_placeholder/Ill_injured";
    public const string PigStatesOverview = "longpigs_placeholder/States_Overview";

    // ---------------------------------------------------------------- full screen menu backgrounds (1920x1080)
    public const string MenuWood = "other_menu_backgrounds/Wood_only";
    public const string MenuPaper = "other_menu_backgrounds/Paper_only";
    public const string MenuPaperOnBoard = "other_menu_backgrounds/Paper_on_Board";
    public const string MenuBolts = "other_menu_backgrounds/Bolts";

    /// <summary>"Butch/Regular", "Butch/Cool", ... (file name = enum name).</summary>
    public static string Butch(LPMood mood) => "Butch/" + mood;

    private static readonly Dictionary<string, Info> table = new Dictionary<string, Info>
    {
        { "Butch/Annoyed", new Info(384, 389) },
        { "Butch/Approving", new Info(394, 387) },
        { "Butch/Cool", new Info(380, 389) },
        { "Butch/Explaining", new Info(632, 362) },
        { "Butch/Laughing", new Info(450, 413) },
        { "Butch/Regular", new Info(606, 394) },
        { "Butch/Thinking", new Info(356, 389) },
        { "boxes/Butch_Box", new Info(575, 318) },
        { "boxes/Clipboard", new Info(459, 642) },
        { "boxes/Interaction_Arrow", new Info(289, 274) },
        { "boxes/Interaction_Box", new Info(921, 614) },
        { "boxes/Main_Board", new Info(1155, 193) },
        { "boxes/Products_Board", new Info(548, 309) },
        { "buildings/Butchery", new Info(296, 377) },
        { "buildings/Conveyer", new Info(377, 288) },
        { "buildings/Dispatchery", new Info(377, 259) },
        { "buildings/Harvestry", new Info(377, 372) },
        { "buildings/Pen", new Info(377, 330) },
        { "buttons/Accept_Ship", new Info(138, 119) },
        { "buttons/Alert", new Info(169, 155) },
        { "buttons/Build_Hammer", new Info(175, 189) },
        { "buttons/Decline", new Info(120, 118) },
        { "buttons/Info", new Info(65, 170) },
        { "buttons/Pause", new Info(100, 125) },
        { "buttons/Play", new Info(99, 125) },
        { "buttons/Settings", new Info(158, 155) },
        { "buttons/Ship_grey", new Info(137, 118) },
        { "buttons_frames/Build_Menu", new Info(257, 257) },
        { "buttons_frames/Info", new Info(257, 257) },
        { "buttons_frames/Pause", new Info(257, 254) },
        { "buttons_frames/Play", new Info(257, 254) },
        { "buttons_frames/Play_2x", new Info(257, 254) },
        { "buttons_frames/Play_3x", new Info(257, 254) },
        { "buttons_frames/Settings", new Info(257, 257) },
        { "frames/Standard_dark", new Info(256, 256, 64, 64, 64, 64) },
        { "frames/Standard_honey", new Info(256, 254, 64, 64, 64, 64) },
        { "frames/Stretched_honey", new Info(524, 256, 80, 64, 80, 64) },
        { "longpigs_placeholder/Fat", new Info(136, 110) },
        { "longpigs_placeholder/Ill_injured", new Info(130, 104) },
        { "longpigs_placeholder/Lightweight", new Info(113, 105) },
        { "longpigs_placeholder/Midweight", new Info(113, 105) },
        { "longpigs_placeholder/Starved", new Info(113, 93) },
        { "longpigs_placeholder/States_Overview", new Info(1536, 1024) },
        { "other_menu_backgrounds/Bolts", new Info(1854, 1037) },
        { "other_menu_backgrounds/Paper_on_Board", new Info(1920, 1080) },
        { "other_menu_backgrounds/Paper_only", new Info(1920, 1080) },
        { "other_menu_backgrounds/Wood_only", new Info(1920, 1080) },
        { "resources/Coin", new Info(305, 337) },
        { "resources/Feed", new Info(515, 480) },
        { "resources/Fresh_Cut", new Info(375, 290) },
        { "resources/GrowMax", new Info(469, 504) },
        { "resources/Mince", new Info(352, 241) },
        { "resources/Sausage", new Info(329, 266) },
        { "resources/Steak", new Info(352, 290) },
        { "resources/Tranquilizer", new Info(492, 480) },
    };

    /// <summary>Native size + border of a known PNG. False for unknown paths.</summary>
    public static bool TryGet(string path, out Info info)
    {
        if (string.IsNullOrEmpty(path)) { info = default; return false; }
        return table.TryGetValue(path, out info);
    }

    /// <summary>9-slice border (L, B, R, T) in native px; zero when the sprite is drawn Simple.</summary>
    public static Vector4 Border(string path) => TryGet(path, out Info i) ? i.Border : Vector4.zero;
}
