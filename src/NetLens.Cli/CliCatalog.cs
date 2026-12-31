namespace NetLens.Cli;

using NetLens.Cli.Parsing;

/// <summary>
/// 命令目录（单一事实源）：声明全部子命令、位置参数、选项与全局选项，解析校验与帮助输出共用同一份规格。
/// 选项名称统一用完整形式（如 <c>--limit</c>），短选项只作为别名。
/// </summary>
public static class CliCatalog
{
    /// <summary>全局选项：可出现在命令前后任意位置（带值选项会占用紧随其后的一个词）。</summary>
    public static IReadOnlyList<CliOptionSpec> GlobalOptions { get; } =
    [
        new("--db", ValueName: "<path>", HelpKey: "Opt.Global.Db"),
        new("--lang", ValueName: "<zh|en>", HelpKey: "Opt.Global.Lang"),
        new("--encoding", ValueName: "<name>", HelpKey: "Opt.Global.Encoding"),
        new("--help", Short: "-h", IsFlag: true, HelpKey: "Opt.Global.Help"),
    ];

    /// <summary>全部命令规格。</summary>
    public static IReadOnlyList<CliCommandSpec> Commands { get; } =
    [
        new CliCommandSpec(
            "import",
            "Cmd.Import.Summary",
            [new CliArgumentSpec("file", Required: true, HelpKey: "Arg.File")],
            [
                new("--name", ValueName: "<name>", HelpKey: "Opt.Import.Name"),
                new("--show", IsFlag: true, HelpKey: "Opt.Import.Show"),
                new("--limit", ValueName: "<N>", HelpKey: "Opt.Import.Limit"),
                new("--filter", ValueName: "<expr>", HelpKey: "Opt.Import.Filter"),
                new("--detail", ValueName: "<packetId>", HelpKey: "Opt.Import.Detail"),
                new("--export", ValueName: "<out.pcapng>", HelpKey: "Opt.Import.Export"),
            ],
            [
                "netlens import samples/demo.pcap",
                "netlens import samples/demo.har --name web",
                "netlens import samples/demo.pcap --name demo --show --limit 20 --filter \"http\"",
                "netlens import samples/demo.pcap --export out.pcapng",
            ]),
        new CliCommandSpec(
            "list",
            "Cmd.List.Summary",
            [],
            [],
            ["netlens list"],
            Aliases: ["ls"]),
        new CliCommandSpec(
            "show",
            "Cmd.Show.Summary",
            [new CliArgumentSpec("sessionId", Required: true, HelpKey: "Arg.SessionId")],
            [
                new("--limit", ValueName: "<N>", HelpKey: "Opt.Show.Limit"),
                new("--after", ValueName: "<seq>", HelpKey: "Opt.Show.After"),
                new("--filter", ValueName: "<expr>", HelpKey: "Opt.Show.Filter"),
            ],
            [
                "netlens show 1 --limit 50",
                "netlens show 1 --after 20 --filter \"tcp\"",
            ]),
        new CliCommandSpec(
            "search",
            "Cmd.Search.Summary",
            [
                new CliArgumentSpec("sessionId", Required: true, HelpKey: "Arg.SessionId"),
                new CliArgumentSpec("text", Required: true, HelpKey: "Arg.Text"),
            ],
            [
                new("--mode", ValueName: "<substring|word|regex|hex|field>", HelpKey: "Opt.Search.Mode"),
                new("--case", IsFlag: true, HelpKey: "Opt.Search.Case"),
                new("--scope", ValueName: "<payload|packet|all>", HelpKey: "Opt.Search.Scope"),
                new("--proto", ValueName: "<name>", HelpKey: "Opt.Search.Proto"),
                new("--filter", ValueName: "<expr>", HelpKey: "Opt.Search.Filter"),
                new("--field", ValueName: "<name>", HelpKey: "Opt.Search.Field"),
                new("--max", ValueName: "<N>", HelpKey: "Opt.Search.Max"),
                new("--after", ValueName: "<packetId>", HelpKey: "Opt.Search.After"),
            ],
            [
                "netlens search 1 example.com",
                "netlens search 1 \"Host:\" --case --proto http --filter \"http\"",
                "netlens search 1 47 45 54 --mode hex",
                "netlens search 1 \"^GET .*\" --mode regex",
            ]),
        new CliCommandSpec(
            "packet",
            "Cmd.Packet.Summary",
            [new CliArgumentSpec("packetId", Required: true, HelpKey: "Arg.PacketId")],
            [
                new("--export", ValueName: "<file>", HelpKey: "Opt.Packet.Export"),
                new("--format", ValueName: "<hex|base64|raw|text>", HelpKey: "Opt.Payload.Format"),
            ],
            [
                "netlens packet 1",
                "netlens packet 1 --export p1.hex --format hex",
                "netlens packet 1 --export p1.txt --format text",
            ]),
        new CliCommandSpec(
            "export",
            "Cmd.Export.Summary",
            [
                new CliArgumentSpec("sessionId", Required: true, HelpKey: "Arg.SessionId"),
                new CliArgumentSpec("outputFile", Required: true, HelpKey: "Arg.OutputFile"),
            ],
            [
                new("--format", ValueName: "<pcapng|har|json|csv|curl|md>", HelpKey: "Opt.Export.Format"),
                new("--no-bodies", IsFlag: true, HelpKey: "Opt.Export.NoBodies"),
                new("--max-body", ValueName: "<N>", HelpKey: "Opt.Export.MaxBody"),
            ],
            [
                "netlens export 1 out.pcapng",
                "netlens export 1 out.har",
                "netlens export 1 out.json --format json",
                "netlens export 1 out.csv",
                "netlens export 1 out.sh --format curl",
                "netlens export 1 report.md",
            ]),
        new CliCommandSpec(
            "flows",
            "Cmd.Flows.Summary",
            [new CliArgumentSpec("sessionId", Required: true, HelpKey: "Arg.SessionId")],
            [],
            ["netlens flows 1"]),
        new CliCommandSpec(
            "follow",
            "Cmd.Follow.Summary",
            [
                new CliArgumentSpec("sessionId", Required: true, HelpKey: "Arg.SessionId"),
                new CliArgumentSpec("flowId", Required: true, HelpKey: "Arg.FlowId"),
            ],
            [
                new("--hex", IsFlag: true, HelpKey: "Opt.Follow.Hex"),
                new("--max", ValueName: "<N>", HelpKey: "Opt.Follow.Max"),
                new("--dir", ValueName: "<forward|reverse>", HelpKey: "Opt.Follow.Dir"),
                new("--export", ValueName: "<file>", HelpKey: "Opt.Follow.Export"),
                new("--format", ValueName: "<hex|base64|raw|text>", HelpKey: "Opt.Payload.Format"),
            ],
            [
                "netlens follow 1 1 --max 65536",
                "netlens follow 1 1 --dir reverse --hex",
                "netlens follow 1 1 --dir forward --export req.hex --format hex",
            ]),
        new CliCommandSpec(
            "exchanges",
            "Cmd.Exchanges.Summary",
            [new CliArgumentSpec("sessionId", Required: true, HelpKey: "Arg.SessionId")],
            [
                new("--method", ValueName: "<M>", HelpKey: "Opt.Exchanges.Method"),
                new("--status", ValueName: "<N>", HelpKey: "Opt.Exchanges.Status"),
                new("--host", ValueName: "<H>", HelpKey: "Opt.Exchanges.Host"),
                new("--path", ValueName: "<P>", HelpKey: "Opt.Exchanges.Path"),
                new("--flow", ValueName: "<N>", HelpKey: "Opt.Exchanges.Flow"),
                new("--limit", ValueName: "<N>", HelpKey: "Opt.Exchanges.Limit"),
            ],
            [
                "netlens exchanges 1 --method GET --status 200",
                "netlens exchanges 1 --host example.com --limit 100",
            ]),
        new CliCommandSpec(
            "exchange",
            "Cmd.Exchange.Summary",
            [
                new CliArgumentSpec("sessionId", Required: true, HelpKey: "Arg.SessionId"),
                new CliArgumentSpec("exchangeId", Required: true, HelpKey: "Arg.ExchangeId"),
            ],
            [],
            ["netlens exchange 1 1"]),
        new CliCommandSpec(
            "apps",
            "Cmd.Apps.Summary",
            [],
            [
                new("--by-app", IsFlag: true, HelpKey: "Opt.Apps.ByApp"),
                new("--search", ValueName: "<text>", HelpKey: "Opt.Apps.Search"),
                new("--include-system", IsFlag: true, HelpKey: "Opt.Apps.IncludeSystem"),
            ],
            [
                "netlens apps",
                "netlens apps --by-app",
                "netlens apps --by-app --search chrome",
                "netlens capture --app 3 --children",
            ]),
        new CliCommandSpec(
            "capture",
            "Cmd.Capture.Summary",
            [],
            [
                new("--list", IsFlag: true, HelpKey: "Opt.Capture.List"),
                new("--iface", ValueName: "<selector>", Repeatable: true, HelpKey: "Opt.Capture.Iface"),
                new("--app", ValueName: "<selector>", Repeatable: true, HelpKey: "Opt.Capture.App"),
                new("--exclude-app", ValueName: "<selector>", Repeatable: true, HelpKey: "Opt.Capture.ExcludeApp"),
                new("--app-id", ValueName: "<AppId>", Repeatable: true, HelpKey: "Opt.Capture.AppId"),
                new("--exclude-app-id", ValueName: "<AppId>", Repeatable: true, HelpKey: "Opt.Capture.ExcludeAppId"),
                new("--children", IsFlag: true, HelpKey: "Opt.Capture.Children"),
                new("--bpf", ValueName: "<expr>", Repeatable: true, HelpKey: "Opt.Capture.Bpf"),
                new("--snaplen", ValueName: "<N>", HelpKey: "Opt.Capture.Snaplen"),
                new("--promisc", IsFlag: true, HelpKey: "Opt.Capture.Promisc"),
                new("--no-promisc", IsFlag: true, HelpKey: "Opt.Capture.NoPromisc"),
                new("--duration", ValueName: "<sec>", HelpKey: "Opt.Capture.Duration"),
                new("--max", ValueName: "<N>", HelpKey: "Opt.Capture.Max"),
                new("--name", ValueName: "<name>", HelpKey: "Opt.Capture.Name"),
                new("--output", ValueName: "<file.pcapng>", HelpKey: "Opt.Capture.Output"),
                new("--proxy", ValueName: "<port>", HelpKey: "Opt.Capture.Proxy"),
                new("--proxy-auth", ValueName: "<user:pass>", HelpKey: "Opt.Capture.ProxyAuth"),
                new("--upstream", ValueName: "<socks5://host:port>", HelpKey: "Opt.Capture.Upstream"),
                new("--system-proxy", IsFlag: true, HelpKey: "Opt.Capture.SystemProxy"),
                new("--scope-file", ValueName: "<file>", HelpKey: "Opt.Capture.ScopeFile"),
                new("--quiet", IsFlag: true, HelpKey: "Opt.Capture.Quiet"),
            ],
            [
                "netlens capture --list",
                "netlens capture --iface 1 --duration 10 --bpf \"tcp port 443\" --output live.pcapng",
                "netlens capture --iface 1 --iface \"Loopback\" --duration 10 --output multi.pcapng",
                "netlens capture --iface \"Wi-Fi\" --max 100",
                "netlens capture --app chrome --children --duration 30",
                "netlens capture --app chrome --exclude-app worker --duration 30",
                "netlens capture --app-id win:name:chrome --children --duration 30",
                "netlens capture --app chrome --scope-file scope.txt --duration 60",
                "netlens capture --iface 1 --proxy 8888 --system-proxy --duration 60",
            ],
            Aliases: ["cap"]),
        new CliCommandSpec(
            "send",
            "Cmd.Send.Summary",
            [],
            [
                new("--transport", ValueName: "<tcp|udp>", HelpKey: "Opt.Send.Transport"),
                new("--host", ValueName: "<host>", HelpKey: "Opt.Send.Host"),
                new("--port", ValueName: "<N>", HelpKey: "Opt.Send.Port"),
                new("--data-hex", ValueName: "<hex>", HelpKey: "Opt.Send.DataHex"),
                new("--data", ValueName: "<text>", HelpKey: "Opt.Send.Data"),
                new("--repeat", ValueName: "<N>", HelpKey: "Opt.Send.Repeat"),
                new("--interval", ValueName: "<ms>", HelpKey: "Opt.Send.Interval"),
                new("--read-response", IsFlag: true, HelpKey: "Opt.Send.ReadResponse"),
            ],
            [
                "netlens send --host 127.0.0.1 --port 9000 --data \"PING\"",
                "netlens send --transport udp --host 127.0.0.1 --port 9001 --data-hex \"50 49 4E 47\" --repeat 3 --interval 200",
            ]),
        new CliCommandSpec(
            "cert",
            "Cmd.Cert.Summary",
            [],
            [
                new("--install", IsFlag: true, HelpKey: "Opt.Cert.Install"),
                new("--machine", IsFlag: true, HelpKey: "Opt.Cert.Machine"),
                new("--export", ValueName: "<file.pem>", HelpKey: "Opt.Cert.Export"),
            ],
            [
                "netlens cert",
                "netlens cert --install",
                "netlens cert --install --machine",
                "netlens cert --export ./netlens-ca.pem",
            ]),
        new CliCommandSpec(
            "wx",
            "Cmd.WeChat.Summary",
            [
                new CliArgumentSpec("action", Required: true, HelpKey: "Arg.WeChat.Action"),
                new CliArgumentSpec("target", Required: false, HelpKey: "Arg.WeChat.Target"),
            ],
            [
                new("--appid", ValueName: "<id>", HelpKey: "Opt.WeChat.AppId"),
                new("--overwrite", IsFlag: true, HelpKey: "Opt.WeChat.Overwrite"),
                new("--revoke", IsFlag: true, HelpKey: "Opt.WeChat.Revoke"),
                new("--file", ValueName: "<path>", HelpKey: "Opt.WeChat.File"),
                new("--max", ValueName: "<N>", HelpKey: "Opt.WeChat.Max"),
            ],
            [
                "netlens wx status",
                "netlens wx consent",
                "netlens wx import pkg.wxapkg --appid wx0123456789abcdef",
                "netlens wx list",
                "netlens wx unpack <packageId> --appid wx0123456789abcdef --overwrite",
                "netlens wx files <packageId>",
                "netlens wx cat <packageId> --file app.js",
                "netlens wx delete <packageId>",
                "netlens wx consent --revoke",
            ]),
        new CliCommandSpec(
            "knowledge",
            "Cmd.Knowledge.Summary",
            [
                new CliArgumentSpec("action", Required: true, HelpKey: "Arg.Knowledge.Action"),
                new CliArgumentSpec("target", Required: false, HelpKey: "Arg.Knowledge.Target"),
            ],
            [
                new("--protocol", ValueName: "<proto>", HelpKey: "Opt.Knowledge.Protocol"),
                new("--value", ValueName: "<text>", HelpKey: "Opt.Knowledge.Value"),
                new("--llm", IsFlag: true, HelpKey: "Opt.Knowledge.Llm"),
            ],
            [
                "netlens knowledge ask \"TCP 三次握手是什么\"",
                "netlens knowledge search dns --protocol dns",
                "netlens knowledge traits 12",
                "netlens knowledge field tcp.flags --protocol tcp",
                "netlens knowledge paths tcp",
                "netlens knowledge gaps",
            ]),
        new CliCommandSpec(
            "help",
            "Cmd.Help.Summary",
            [new CliArgumentSpec("command", Required: false, HelpKey: "Arg.Command")],
            [],
            [
                "netlens --help",
                "netlens help capture",
            ],
            Aliases: ["h", "?"]),
    ];

    /// <summary>总帮助中展示的常用示例（命令行本身与语言无关）。</summary>
    public static IReadOnlyList<string> Examples { get; } =
    [
        "netlens import samples/demo.pcap --show --limit 20",
        "netlens capture --list",
        "netlens apps",
        "netlens apps --by-app --search chrome",
        "netlens capture --iface 1 --duration 10 --bpf \"tcp port 443\" --output live.pcapng",
        "netlens capture --iface 1 --app chrome --children --duration 30",
        "netlens show 1 --limit 50 --filter \"tcp\"",
        "netlens search 1 example.com --proto http",
        "netlens export 1 out.har",
        "netlens list --lang en --encoding utf-8",
    ];
}
