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
        bool playersSet = false;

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

        // Race index: explicit race, or system (1..12) mapped to its first race
        // (the group starts in the race→system table $04:A240).
        if (args["race"] is JsonValue) race = Int(args, "race");
        else if (args["planet"] is JsonValue)
        {
            int p = Int(args, "planet");
            if (p < 1 || p > Program.SystemNames.Length) throw new FormatException("planet must be 1-12");
            race = Program.PlanetToRace(p);
        }

        Opt("P1Boost", "boost");
        if (args["credits"] is JsonValue) st.SetInput(F("P1Credits"), GameLimits.MoneyToCredits(Int(args, "credits")));
        Opt("P1Engine", "engine");
        Opt("P1Gearbox", "gearbox");
        Opt("P1Tires", "tires");
        Opt("P1Armor", "armor");
        if (args["paint"] is JsonValue p1p && p1p.TryGetValue<int>(out var p1paint))
            st.SetInput(F("P1Paint"), p1paint - 1);   // user-facing 1-7, stored 0-6
        Opt("P2Boost", "p2_boost");
        if (args["p2_credits"] is JsonValue) st.SetInput(F("P2Credits"), GameLimits.MoneyToCredits(Int(args, "p2_credits")));
        Opt("P2Engine", "p2_engine");
        Opt("P2Gearbox", "p2_gearbox");
        Opt("P2Tires", "p2_tires");
        Opt("P2Armor", "p2_armor");
        if (args["p2_paint"] is JsonValue p2p && p2p.TryGetValue<int>(out var p2paint))
            st.SetInput(F("P2Paint"), p2paint - 1);

        ApplyOwnedSpec(st, Program.P1Owned, args["owned"]);
        ApplyOwnedSpec(st, Program.P2Owned, args["p2_owned"]);
        if (race.HasValue) st.Set(F("Race"), race.Value);
        if (args["difficulty"] is JsonValue dv && dv.TryGetValue<int>(out var diffVal))
            st.SetInput(F("Difficulty"), diffVal);   // 0 Easy / 1 Medium / 2 Hard
        if (args["players"] is JsonValue pv && pv.TryGetValue<int>(out var playersVal))
        {
 if (playersVal is not (1 or 2 or 3)) throw new FormatException("players must be 1, 2 or 3 (3 = 1P Split)");
 // Published barcodes: 2P = $021 (bits 0+5), 1P Split = $001
 // (bit 0 set, bit 5 clear), 1P full = $000.
 int modeWord = playersVal switch { 2 => 0x21, 3 => 0x01, _ => 0x00 };
 mode = modeWord | (st.Get(F("Difficulty")) << 8);
            st.Set(F("ModeFlag0"), mode & 1);
            st.Set(F("ModeFlag5"), (mode >> 5) & 1);
            playersSet = true;
        }
        if (args["mode"] is JsonValue mv && mv.TryGetValue<int>(out var rawMode))
        {
            mode = rawMode;
            st.Set(F("ModeFlag0"), mode & 1);
            st.Set(F("ModeFlag5"), (mode >> 5) & 1);
            st.Set(F("Difficulty"), (mode >> 8) & 3);
            playersSet = false;   // raw mode overrides the players shortcut
        }

        string pw = PasswordCodec.Generate(st);
        return ToolResult(new JsonObject
        {
            ["password"] = pw,
            ["password_minimal"] = PasswordCodec.GenerateMinimal(st),   // 19-char form the game prints
            ["difficulty"] = st.Get(F("Difficulty")),
            ["players"] = Program.PlayersOf(st),
            ["race"] = st.Get(F("Race")),
            ["money"] = GameLimits.CreditsToMoney(st.Get(F("P1Credits"))),
            ["engine"] = st.Get(F("P1Engine")),
            ["gearbox"] = st.Get(F("P1Gearbox")),
            ["tires"] = st.Get(F("P1Tires")),
            ["armor"] = st.Get(F("P1Armor")),
            ["boost"] = st.Get(F("P1Boost")),
            ["owned"] = OwnedMaskOf(st, Program.P1Owned),
            ["paint"] = st.Get(F("P1Paint")) + 1,
 ["mode"] = st.Get(F("ModeFlag0")) | (st.Get(F("ModeFlag5")) << 5) | (st.Get(F("Difficulty")) << 8),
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
            ["players"] = Program.PlayersOf(p.State),
            ["difficulty"] = p.State.Get(FieldTable.All.First(f => f.Name == "Difficulty")),
            ["p1_money"] = GameLimits.CreditsToMoney(p.State.Get(FieldTable.All.First(f => f.Name == "P1Credits"))),
            ["p2_money"] = GameLimits.CreditsToMoney(p.State.Get(FieldTable.All.First(f => f.Name == "P2Credits"))),
            ["system"] = Program.SystemOfRace(p.State.Get(FieldTable.All.First(f => f.Name == "Race"))),
            ["password_minimal"] = PasswordCodec.FormatMinimal(p.Symbols),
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

    static void ApplyOwnedSpec(GameState st, string[] fields, JsonNode? spec)
    {
        if (spec is not JsonValue v) return;
        int mask;
        if (v.TryGetValue<string>(out var s))
            mask = s.Equals("all", StringComparison.OrdinalIgnoreCase) ? 0x1F
                 : s.Equals("none", StringComparison.OrdinalIgnoreCase) ? 0
                 : int.Parse(s);
        else if (!v.TryGetValue<int>(out mask))
            return;
        Program.ApplyOwned(st, fields, mask);
    }

    static int OwnedMaskOf(GameState st, string[] fields) => Program.OwnedMask(st, fields);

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
            ["description"] = "Generate a Top Gear 3000 password from a game state: stage (planet 1-12 = system Merak..Kraz, or raw race 0-46), money in real dollars 0-8,191,000 (stored as thousands; the game shows exactly this amount), paint (1-7), difficulty (0 Easy / 1 Medium / 2 Hard, carried in $7E:03DC bits 8-9), car parts (engine/gearbox/tires/armor/boost 0-7, displayed as LV.1-LV.8; levels 6-7 = LV.7-LV.8 are only supported by the SA-1 edition build with TG_SA1_PARTTABLE=1, the stock game reads past its 6-entry tables), and owned special items (bitmask or all/none: Jump, Attractor, Warp, Infra-red, White out). Car model is NOT carried (chosen on the car-select screen). Player 2 fields take a p2_ prefix. Returns the 21-char password and the 19-char barcode form the game prints.",
            ["inputSchema"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["planet"] = new JsonObject { ["type"] = "integer", ["description"] = "System 1-12: Merak, Zosmar, Sarin, Alderam, Kajam, Lesath, Miram, Subrat, Toygeta, Vega 5, Naosphein, Kraz (maps to the system's first race index)" },
                    ["race"] = new JsonObject { ["type"] = "integer", ["description"] = "Raw race/progress index 0-46 ($7E:0444); overrides planet" },
                    ["credits"] = new JsonObject { ["type"] = "integer", ["description"] = "P1 money in real dollars 0-8,191,000 (stored as thousands; shown 1:1 in game)" },
                    ["engine"] = new JsonObject { ["type"] = "integer", ["description"] = "Engine level 0-7 (LV.1-LV.8; 6-7 SA-1 edition only *)" },
                    ["gearbox"] = new JsonObject { ["type"] = "integer", ["description"] = "Gearbox level 0-7 (LV.1-LV.8; 6-7 SA-1 edition only *)" },
                    ["tires"] = new JsonObject { ["type"] = "integer", ["description"] = "Tires level 0-7 (LV.1-LV.8; 6-7 SA-1 edition only *)" },
                    ["boost"] = new JsonObject { ["type"] = "integer", ["description"] = "Boost level 0-7 (LV.1-LV.8; 6-7 SA-1 edition only *; the shop's 6th upgrade)" },
                    ["owned"] = new JsonObject { ["type"] = new JsonArray("integer", "string"), ["description"] = "P1 owned items bitmask 0-31 or all/none: bit0 Jump, 1 Attractor, 2 Warp, 3 Infra-red, 4 White out" },
                    ["armor"] = new JsonObject { ["type"] = "integer", ["description"] = "Armor level 0-7 (LV.1-LV.8; 6-7 SA-1 edition only *)" },
                    ["paint"] = new JsonObject { ["type"] = "integer", ["description"] = "P1 paint colour 1-7" },
                    ["difficulty"] = new JsonObject { ["type"] = "integer", ["description"] = "0 Easy / 1 Medium / 2 Hard ($7E:03DC bits 8-9)" },
 ["players"] = new JsonObject { ["type"] = "integer", ["description"] = "1, 2 or 3. 2 encodes $03DC bits 0+5 ($021) and enables P2 fields; 3 = 1P Split (mode $001: bit 0 set, bit 5 clear), like the game's published split barcodes" },
 ["mode"] = new JsonObject { ["type"] = "integer", ["description"] = "Raw $7E:03DC bits 0-9 (overrides players/difficulty)" },
                    ["p2_credits"] = new JsonObject { ["type"] = "integer", ["description"] = "P2 money in real dollars 0-8,191,000" },
                    ["p2_engine"] = new JsonObject { ["type"] = "integer", ["description"] = "P2 engine 0-7 (LV.1-LV.8; 6-7 SA-1 edition only *)" },
                    ["p2_gearbox"] = new JsonObject { ["type"] = "integer", ["description"] = "P2 gearbox 0-7 (LV.1-LV.8; 6-7 SA-1 edition only *)" },
                    ["p2_tires"] = new JsonObject { ["type"] = "integer", ["description"] = "P2 tires 0-7 (LV.1-LV.8; 6-7 SA-1 edition only *)" },
                    ["p2_boost"] = new JsonObject { ["type"] = "integer", ["description"] = "P2 boost level 0-7 (LV.1-LV.8; 6-7 SA-1 edition only *)" },
                    ["p2_owned"] = new JsonObject { ["type"] = new JsonArray("integer", "string"), ["description"] = "P2 owned items bitmask (5 bits, same order), or all/none" },
                    ["p2_armor"] = new JsonObject { ["type"] = "integer", ["description"] = "P2 armor 0-7 (LV.1-LV.8; 6-7 SA-1 edition only *)" },
                    ["p2_paint"] = new JsonObject { ["type"] = "integer", ["description"] = "P2 paint colour 1-7" },
                },
            },
        },
        new JsonObject
        {
            ["name"] = "tg3k_decode",
            ["description"] = "Decode a Top Gear 3000 password — the game's 19-char barcode form or the full 21-char form (alphabet BCDFGHJKLN?PQRSTVWXYZ0123456789M) — and verify its checksum. Returns every stored field.",
            ["inputSchema"] = new JsonObject
            {
                ["type"] = "object",
                ["required"] = new JsonArray("password"),
                ["properties"] = new JsonObject
                {
                    ["password"] = new JsonObject { ["type"] = "string", ["description"] = "19-char (game barcode) or 21-char password" },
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
