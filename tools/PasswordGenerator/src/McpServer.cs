// McpServer.cs - MCP stdio server exposing the password codec as tools.
//
//   dotnet run -- mcp
//
// Same JSON-RPC framing as RomPatcherCs (one JSON-RPC 2.0 request per line on
// stdin, one response per line on stdout; human output moves to stderr).
// Tools:
//   tg3k_generate - build a password from stage / items / credits options
//   tg3k_decode   - decode a password, verify its checksum
//   tg3k_cheats   - list the secret keyword passwords

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Tg3kPassword;

public static class McpServer
{
    static readonly string[] SupportedProtocolVersions = {
        "2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05",
    };

    public static int Run()
    {
        var standardOutput = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false))
        {
            AutoFlush = true,
        };
        Console.SetOut(Console.Error);

        string? line;
        while ((line = Console.ReadLine()) != null)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var response = HandleMessage(line);
            if (response != null) standardOutput.WriteLine(response);
        }

        return 0;
    }

    internal static string? HandleMessage(string line)
    {
        JsonNode? request;
        try
        {
            request = JsonNode.Parse(line);
        }
        catch (JsonException)
        {
            return RpcError(null, -32700, "Parse error");
        }

        if (request is not JsonObject message)
            return RpcError(null, -32600, "Invalid request");
        var id = message["id"]?.DeepClone();
        if (message["jsonrpc"] is not JsonValue versionNode ||
            !versionNode.TryGetValue<string>(out var version) ||
            version != "2.0" ||
            message["method"] is not JsonValue methodNode ||
            !methodNode.TryGetValue<string>(out var method))
            return RpcError(id, -32600, "Invalid request");

        var hasId = message.ContainsKey("id");
        if (!hasId) return null;

        var parameters = message["params"] as JsonObject ?? new JsonObject();
        try
        {
            return method switch
            {
                "initialize" => RpcResult(id, new JsonObject
                {
                    ["protocolVersion"] = NegotiateVersion(parameters),
                    ["capabilities"] = new JsonObject
                    {
                        ["tools"] = new JsonObject { ["listChanged"] = false },
                    },
                    ["serverInfo"] = new JsonObject
                    {
                        ["name"] = "tg3k-password",
                        ["version"] = "1.0.0",
                    },
                }),
                "ping" => RpcResult(id, new JsonObject()),
                "tools/list" => RpcResult(id, new JsonObject { ["tools"] = ToolDefinitions() }),
                "tools/call" => RpcResult(id, CallTool(
                    GetString(parameters, "name") ?? "",
                    parameters["arguments"] as JsonObject ?? new JsonObject())),
                "resources/list" => RpcResult(id, new JsonObject { ["resources"] = new JsonArray() }),
                "resources/templates/list" => RpcResult(id, new JsonObject { ["resourceTemplates"] = new JsonArray() }),
                "prompts/list" => RpcResult(id, new JsonObject { ["prompts"] = new JsonArray() }),
                _ => RpcError(id, -32601, "Method not found: " + method),
            };
        }
        catch (Exception e)
        {
            return RpcError(id, -32603, e.Message);
        }
    }

    static string NegotiateVersion(JsonObject parameters)
    {
        if (parameters["protocolVersion"] is JsonValue v && v.TryGetValue<string>(out var requested)
            && Array.IndexOf(SupportedProtocolVersions, requested) >= 0)
            return requested;
        return SupportedProtocolVersions[0];
    }

    static JsonObject CallTool(string name, JsonObject arguments)
    {
        try
        {
            return name switch
            {
                "tg3k_generate" => GenerateTool(arguments),
                "tg3k_decode" => DecodeTool(arguments),
                "tg3k_cheats" => CheatsTool(),
                _ => ToolResult("Unknown tool '" + name + "'. Call tools/list for available tools.", isError: true),
            };
        }
        catch (Exception e)
        {
            return ToolResult(e.Message, isError: true);
        }
    }

    // ---- tools -------------------------------------------------------------

    static JsonObject GenerateTool(JsonObject args)
    {
        var st = new GameState();
        int? race = null;
        int mode = 0;

        static Field F(string name) => FieldTable.All.First(f => f.Name == name);
        static int Int(JsonObject a, string key, int? fallback = null)
        {
            if (a[key] is not JsonValue v) return fallback ?? throw new FormatException("missing argument " + key);
            if (v.TryGetValue<int>(out var i)) return i;
            throw new FormatException(key + " must be an integer");
        }
        void Opt(string key, string field)
        {
            if (args[field] is not null) st.SetInput(F(key), Int(args, field));
        }

        // Race index: explicit --race, or planet (1..12) mapped to the value
        // the game's own planet-warp cheats write.
        if (args["race"] is JsonValue) race = Int(args, "race");
        else if (args["planet"] is JsonValue)
        {
            int p = Int(args, "planet");
            int[] warp = { 0, 3, 7, 11, 15, 20, 24, 28, 32, 35, 39, 42 };
            if (p < 1 || p > warp.Length) throw new FormatException("planet must be 1-12");
            race = warp[p - 1];
        }

        Opt("P1Credits", "credits");
        Opt("P1Engine", "engine");
        Opt("P1Gearbox", "gearbox");
        Opt("P1Tires", "tires");
        Opt("P1Armor", "armor");
        Opt("P1CarModel", "car");
        Opt("P1Difficulty", "difficulty");
        Opt("P2Credits", "p2_credits");
        Opt("P2Engine", "p2_engine");
        Opt("P2Gearbox", "p2_gearbox");
        Opt("P2Tires", "p2_tires");
        Opt("P2Armor", "p2_armor");
        Opt("P2CarModel", "p2_car");
        Opt("P2Difficulty", "p2_difficulty");

        ApplyWeapons(st, "P1", args["weapons"]);
        ApplyWeapons(st, "P2", args["p2_weapons"]);
        if (args["boost"] is JsonValue b && b.TryGetValue<bool>(out var boost) && boost)
            st.Set(F("P1Boost"), 1);
        if (args["p2_boost"] is JsonValue pb && pb.TryGetValue<bool>(out var p2boost) && p2boost)
            st.Set(F("P2Boost"), 1);

        if (race.HasValue) st.Set(F("Race"), race.Value);
        if (args["mode"] is JsonValue mv && mv.TryGetValue<int>(out var rawMode))
        {
            mode = rawMode;
            st.Set(F("ModeFlag0"), mode & 1);
            st.Set(F("ModeFlag5"), (mode >> 5) & 1);
            st.Set(F("ModeFlag8"), (mode >> 8) & 3);
        }
        else if (race.HasValue && (st.Get(F("ModeFlag8")) == 0))
        {
            st.Set(F("ModeFlag8"), 3);   // championship-in-progress, matches CLI default
        }

        string pw = PasswordCodec.Generate(st);
        return ToolResult(new JsonObject
        {
            ["password"] = pw,
            ["race"] = st.Get(F("Race")),
            ["credits"] = st.Get(F("P1Credits")),
            ["engine"] = st.Get(F("P1Engine")),
            ["gearbox"] = st.Get(F("P1Gearbox")),
            ["tires"] = st.Get(F("P1Tires")),
            ["armor"] = st.Get(F("P1Armor")),
            ["boost"] = st.Get(F("P1Boost")) != 0,
            ["weapons"] = WeaponsMask(st, "P1"),
            ["car"] = st.Get(F("P1CarModel")),
            ["difficulty"] = st.Get(F("P1Difficulty")),
            ["mode"] = st.Get(F("ModeFlag0")) | (st.Get(F("ModeFlag5")) << 5) | (st.Get(F("ModeFlag8")) << 8),
            ["checksum"] = ChecksumOf(st),
        });
    }

    static JsonObject DecodeTool(JsonObject args)
    {
        if (args["password"] is not JsonValue pv || !pv.TryGetValue<string>(out var pw) || string.IsNullOrWhiteSpace(pw))
            throw new FormatException("missing argument password");

        string? cheat = PasswordCodec.MatchCheat(pw);
        if (cheat != null)
        {
            var eff = PasswordCodec.Cheats.First(c => c.Keyword == cheat).Effect;
            return ToolResult(new JsonObject { ["cheat"] = cheat, ["effect"] = eff });
        }

        var p = PasswordCodec.Parse(pw);
        var o = new JsonObject
        {
            ["password"] = PasswordCodec.Format(p.Symbols),
            ["checksum_valid"] = p.ChecksumMatches,
            ["stored_checksum"] = p.StoredChecksum,
            ["computed_checksum"] = p.ComputedChecksum,
            ["race"] = p.State.Get(FieldTable.All.First(f => f.Name == "Race")),
        };
        foreach (var f in FieldTable.All.Where(f => f.Name.StartsWith("P1", StringComparison.Ordinal)))
            o[f.Name] = p.State.Get(f);
        foreach (var f in FieldTable.All.Where(f => f.Name.StartsWith("P2", StringComparison.Ordinal)))
            o[f.Name] = p.State.Get(f);
        return ToolResult(o);
    }

    static JsonObject CheatsTool() => ToolResult(new JsonObject
    {
        ["cheats"] = new JsonArray(PasswordCodec.Cheats
            .Select(c => (JsonNode)new JsonObject { ["keyword"] = c.Keyword, ["effect"] = c.Effect })
            .ToArray()),
    });

    static void ApplyWeapons(GameState st, string player, JsonNode? spec)
    {
        if (spec is not JsonValue v) return;
        var slots = FieldTable.All.Where(f => f.Name.StartsWith(player + "Weapon", StringComparison.Ordinal))
                                  .OrderBy(f => f.Name).ToArray();
        int mask;
        if (v.TryGetValue<string>(out var s))
            mask = s.Equals("all", StringComparison.OrdinalIgnoreCase) ? 0x1F
                 : s.Equals("none", StringComparison.OrdinalIgnoreCase) ? 0
                 : int.Parse(s);
        else if (!v.TryGetValue<int>(out mask))
            return;
        int max = (1 << slots.Length) - 1;
        if (mask < 0 || mask > max) throw new FormatException($"weapons must be 0-{max} or all/none");
        for (int b = 0; b < slots.Length; b++)
            st.Set(slots[b], (mask >> b) & 1);
    }

    static int WeaponsMask(GameState st, string player)
    {
        int m = 0;
        foreach (var f in FieldTable.All.Where(f => f.Name.StartsWith(player + "Weapon", StringComparison.Ordinal)))
            m |= st.Get(f) << (f.Name[^1] - '1');
        return m;
    }

    static int ChecksumOf(GameState st)
    {
        // The 10-bit checksum Generate embeds in chars 20-21 ($0A:BC32 chain):
        // the running sum of the top word ($0DCA) after every pushed bit.
        var reg = new ShiftRegister();
        int chk = 0;
        foreach (var f in FieldTable.All)
        {
            int v = st.Get(f) ^ FieldTable.XorKey[f.Bits];
            for (int i = 0; i < f.Bits; i++)
            {
                reg.Push(v & 1);
                v >>= 1;
                chk = (chk + reg.Top) & 0xFFFF;
            }
        }
        return chk & 0x3FF;
    }

    static JsonObject ToolResult(JsonObject payload) => new()
    {
        ["content"] = new JsonArray(new JsonObject
        {
            ["type"] = "text",
            ["text"] = payload.ToJsonString(new JsonSerializerOptions { WriteIndented = true }),
        }),
        ["structuredContent"] = payload,
    };

    static JsonObject ToolResult(string text, bool isError = false) => new()
    {
        ["content"] = new JsonArray(new JsonObject
        {
            ["type"] = "text",
            ["text"] = text,
        }),
        ["isError"] = isError,
    };

    static JsonArray ToolDefinitions() => new(
    [
        new JsonObject
        {
            ["name"] = "tg3k_generate",
            ["description"] = "Generate a Top Gear 3000 password from a game state: stage (planet/race), credits (money, 0-8191), car parts (engine/gearbox/tires/armor 0-5, displayed as LV.1-LV.6), boost, weapon slots (bitmask or all/none), car model (0-3: CHEETAH/DEMON/PHANTOM/PEGASUS) and difficulty (0-2: EASY/MEDIUM/HARD). Player 2 fields take a p2_ prefix. Returns the 21-character password.",
            ["inputSchema"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["planet"] = new JsonObject { ["type"] = "integer", ["description"] = "Planet/stage 1-12 (mapped to the race index the game writes)" },
                    ["race"] = new JsonObject { ["type"] = "integer", ["description"] = "Raw race/progress index 0-63 ($7E:0444); overrides planet" },
                    ["credits"] = new JsonObject { ["type"] = "integer", ["description"] = "P1 credits 0-8191 (stored mod 8192)" },
                    ["engine"] = new JsonObject { ["type"] = "integer", ["description"] = "Engine level 0-5 (LV.1-LV.6)" },
                    ["gearbox"] = new JsonObject { ["type"] = "integer", ["description"] = "Gearbox level 0-5 (LV.1-LV.6)" },
                    ["tires"] = new JsonObject { ["type"] = "integer", ["description"] = "Tires level 0-5 (LV.1-LV.6)" },
                    ["armor"] = new JsonObject { ["type"] = "integer", ["description"] = "Armor level 0-5 (LV.1-LV.6)" },
                    ["boost"] = new JsonObject { ["type"] = "boolean", ["description"] = "Equip boost" },
                    ["weapons"] = new JsonObject { ["type"] = new JsonArray("integer", "string"), ["description"] = "P1 weapon slots 0-31 bitmask, or all/none" },
                    ["car"] = new JsonObject { ["type"] = "integer", ["description"] = "P1 car 0-3 (CHEETAH/DEMON/PHANTOM/PEGASUS)" },
                    ["difficulty"] = new JsonObject { ["type"] = "integer", ["description"] = "P1 difficulty 0-2 (EASY/MEDIUM/HARD)" },
                    ["mode"] = new JsonObject { ["type"] = "integer", ["description"] = "Raw $7E:03DC mode bits 0-9 (default $300 with a stage set)" },
                    ["p2_credits"] = new JsonObject { ["type"] = "integer", ["description"] = "P2 credits 0-8191" },
                    ["p2_engine"] = new JsonObject { ["type"] = "integer", ["description"] = "P2 engine 0-5" },
                    ["p2_gearbox"] = new JsonObject { ["type"] = "integer", ["description"] = "P2 gearbox 0-5" },
                    ["p2_tires"] = new JsonObject { ["type"] = "integer", ["description"] = "P2 tires 0-5" },
                    ["p2_armor"] = new JsonObject { ["type"] = "integer", ["description"] = "P2 armor 0-5" },
                    ["p2_boost"] = new JsonObject { ["type"] = "boolean", ["description"] = "P2 equip boost" },
                    ["p2_weapons"] = new JsonObject { ["type"] = new JsonArray("integer", "string"), ["description"] = "P2 weapon slots bitmask (5 slots), or all/none" },
                    ["p2_car"] = new JsonObject { ["type"] = "integer", ["description"] = "P2 car 0-3" },
                    ["p2_difficulty"] = new JsonObject { ["type"] = "integer", ["description"] = "P2 difficulty 0-2 (game copies P1's at 2P race start)" },
                },
            },
        },
        new JsonObject
        {
            ["name"] = "tg3k_decode",
            ["description"] = "Decode a Top Gear 3000 password (21 characters from BCDFGHJKLN?PQRSTVWXYZ0123456789M) and verify its checksum. Returns every stored field.",
            ["inputSchema"] = new JsonObject
            {
                ["type"] = "object",
                ["required"] = new JsonArray("password"),
                ["properties"] = new JsonObject
                {
                    ["password"] = new JsonObject { ["type"] = "string", ["description"] = "The 21-character password" },
                },
            },
        },
        new JsonObject
        {
            ["name"] = "tg3k_cheats",
            ["description"] = "List the secret keyword passwords (planet warps, credits roll, easter eggs) and their effects.",
            ["inputSchema"] = new JsonObject { ["type"] = "object", ["properties"] = new JsonObject() },
        },
    ]);

    // ---- JSON-RPC plumbing -------------------------------------------------

    static string? GetString(JsonObject o, string key) =>
        o[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    static string RpcResult(JsonNode? id, JsonNode result) => new JsonObject
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id?.DeepClone(),
        ["result"] = result,
    }.ToJsonString();

    static string RpcError(JsonNode? id, int code, string message) => new JsonObject
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id?.DeepClone(),
        ["error"] = new JsonObject
        {
            ["code"] = code,
            ["message"] = message,
        },
    }.ToJsonString();
}
