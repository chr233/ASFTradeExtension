using ArchiSteamFarm.Core;
using ArchiSteamFarm.Helpers.Json;
using ArchiSteamFarm.Plugins.Interfaces;
using ArchiSteamFarm.Steam;
using ArchiSteamFarm.Steam.Storage;
using ASFTradeExtension.Core;
using ASFTradeExtension.Data.Plugin;
using System.ComponentModel;
using System.Composition;
using System.Reflection;
using System.Text;
using System.Text.Json;

namespace ASFTradeExtension;

[Export(typeof(IPlugin))]
internal sealed class ASFTradeExtension : IASF, IBot, IBotCommand, IGitHubPluginUpdates
{
    private const string ShortName = "ATE";

    private bool ASFEBridge;

    private Timer? StatisticTimer;
    public static PluginConfig Config => Utils.Config;

    /// <summary>
    /// 获取插件信息
    /// </summary>
    private string PluginInfo => $"{Name} ({ShortName}) {Version}";

    public string Name => "ASF Trade Extension";
    public Version Version => MyVersion;

    public bool CanUpdate => true;
    public string RepositoryName => "chr233/ASFTradeExtension";

    /// <summary>
    /// ASF启动事件
    /// </summary>
    /// <param name="additionalConfigProperties"></param>
    /// <returns></returns>
    public Task OnASFInit(IReadOnlyDictionary<string, JsonElement>? additionalConfigProperties = null, CancellationToken cancelToken = default)
    {
        PluginConfig? config = null;

        if (additionalConfigProperties != null)
        {
            foreach (var (configProperty, configValue) in additionalConfigProperties)
            {
                if (configProperty == "ASFEnhance" && configValue.ValueKind == JsonValueKind.Object)
                {
                    try
                    {
                        config = configValue.ToJsonObject<PluginConfig>();
                        if (config != null)
                        {
                            break;
                        }
                    }
                    catch (Exception ex)
                    {
                        ASFLogger.LogGenericException(ex);
                    }
                }
            }
        }

        Utils.Config = config ?? new PluginConfig();

        var sb = new StringBuilder();

        //使用协议
        if (!Config.EULA)
        {
            sb.AppendLine();
            sb.AppendLine(Langs.Line);
            sb.AppendLineFormat(Langs.EulaWarning, Name);
            sb.AppendLine(Langs.Line);
        }

        if (Config.MaxItemPerTrade < byte.MaxValue)
        {
            Config.MaxItemPerTrade = byte.MaxValue;
        }

        if (Config.CacheTTL < 300)
        {
            Config.CacheTTL = 300;
        }

        if (sb.Length > 0)
        {
            ASFLogger.LogGenericWarning(sb.ToString());
        }

        //统计
        if (Config.Statistic && !ASFEBridge)
        {
            var request = new Uri("https://asfe.chrxw.com/asftradeextension");
            StatisticTimer = new Timer(
                async void (_) =>
                {
                    try
                    {
                        await ASF.WebBrowser!.UrlGetToHtmlDocument(request).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        ASFLogger.LogGenericException(ex);
                    }
                },
                null,
                TimeSpan.FromSeconds(180),
                TimeSpan.FromHours(24)
            );
        }

        return CardSetCache.SaveCacheFile();
    }

    /// <summary>
    /// 插件加载事件
    /// </summary>
    /// <returns></returns>
    public Task OnLoaded( CancellationToken cancelToken = default)
    {
        ASFLogger.LogGenericInfo(Langs.PluginContact);
        ASFLogger.LogGenericInfo(Langs.PluginInfo);

        var flag = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        var handler = typeof(ASFTradeExtension).GetMethod(nameof(ResponseCommand), flag);

        const string pluginId = nameof(ASFTradeExtension);
        const string cmdPrefix = "ATE";
        const string repoName = "ASFTradeExtension";

        ASFEBridge = AdapterBridge.InitAdapter(Name, pluginId, cmdPrefix, repoName, handler);

        if (ASFEBridge)
        {
            ASFLogger.LogGenericDebug(Langs.ASFEnhanceRegisterSuccess);
        }
        else
        {
            ASFLogger.LogGenericInfo(Langs.ASFEnhanceRegisterFailed);
            ASFLogger.LogGenericWarning(Langs.PluginStandalongMode);
        }

        return CardSetCache.LoadCacheFile();
    }

    public Task OnBotDestroy(Bot bot, CancellationToken cancelToken = default)
    {
        CoreHandlers.TryRemove(bot, out _);
        return Task.CompletedTask;
    }

    public Task OnBotInit(Bot bot, CancellationToken cancelToken = default)
    {
        var botHandler = new InventoryHandler(bot);
        CoreHandlers.TryAdd(bot, botHandler);
        return Task.CompletedTask;
    }

    /// <summary>
    /// 处理命令事件
    /// </summary>
    /// <param name="bot"></param>
    /// <param name="access"></param>
    /// <param name="message"></param>
    /// <param name="args"></param>
    /// <param name="steamId"></param>
    /// <returns></returns>
    /// <exception cref="InvalidEnumArgumentException"></exception>
    /// <exception cref="InvalidOperationException"></exception>
    public async Task<string?> OnBotCommand(Bot bot, EBotUserAccess access, string message, string[] args, ulong steamId , CancellationToken cancelToken = default)
    {
        if (ASFEBridge)
        {
            return null;
        }

        if (!Enum.IsDefined(access))
        {
            throw new InvalidEnumArgumentException(nameof(access), (int)access, typeof(EBotUserAccess));
        }

        try
        {
            var cmd = args[0].ToUpperInvariant();

            if (cmd.StartsWith($"{ShortName}."))
            {
                cmd = cmd[4..];
            }

            var task = ResponseCommand(bot, access, cmd, args);
            if (task != null)
            {
                return await task.ConfigureAwait(false);
            }

            return null;
        }
        catch (Exception ex)
        {
            _ = Task.Run(async () =>
            {
                await Task.Delay(500).ConfigureAwait(false);
                ASFLogger.LogGenericException(ex);
            }).ConfigureAwait(false);

            return ex.StackTrace;
        }
    }

    /// <summary>
    /// 处理命令
    /// </summary>
    /// <param name="bot"></param>
    /// <param name="access"></param>
    /// <param name="cmd"></param>
    /// <param name="args"></param>
    /// <returns></returns>
    /// <exception cref="InvalidOperationException"></exception>
    private Task<string>? ResponseCommand(Bot bot, EBotUserAccess access, string cmd, string[] args, CancellationToken cancelToken = default)
    {
        var argLength = args.Length;

        var autoConfirm = false;
        if (cmd.StartsWith('2'))
        {
            autoConfirm = true;
            cmd = cmd[1..];
        }

        return argLength switch
        {
            0 => throw new InvalidOperationException(nameof(args)),
            1 => cmd switch //不带参数
            {
                //插件信息
                "ASFTRADEEXTENSION" or
                "ATE" when access >= EBotUserAccess.FamilySharing =>
                    Task.FromResult(PluginInfo),

                "GETMASTERBOT" or
                "GETMASTER" or
                "GM" when access >= EBotUserAccess.Master =>
                    Task.FromResult(Command.ResponseGetMasterBot()),

                "SETMASTERBOT" or
                "SETMASTER" or
                "SM" when access >= EBotUserAccess.Master =>
                    Command.ResponseSetMasterBot(bot),

                "GETEXCLUDELIST" or
                "GETEXCLUDE" or
                "GE" when access >= EBotUserAccess.Master =>
                    Task.FromResult(Command.ResponseGetExcludeList()),

                "SETEXCLUDELIST" or
                "SETEXCLUDE" or
                "SE" when access >= EBotUserAccess.Master =>
                    Command.ResponseSetExcludeList(null),

                //获取卡牌信息
                "FULLSETLIST" or
                "FSL" when access >= EBotUserAccess.Master =>
                    Command.ResponseFullSetList(null, false),

                "FULLSETLISTFOIL" or
                "FSLF" when access >= EBotUserAccess.Master =>
                    Command.ResponseFullSetList(null, true),

                //获取宝珠信息
                "GEMSINFO" or
                "GI" when access >= EBotUserAccess.Master =>
                    Command.ResponseGemsInfo(),

                //重新加载库存
                "RELOADCACHE" when access >= EBotUserAccess.Master =>
                    Command.ResponseReloadCache(),

                //清除库存缓存
                "CLEARCACHE" when access >= EBotUserAccess.Master =>
                    Command.ResponseClearCache(),

                _ => null
            },
            _ => cmd switch //带参数
            {
                "GETMASTERBOT" or
                "GETMASTER" or
                "GM" when access >= EBotUserAccess.Master =>
                    Task.FromResult(Command.ResponseGetMasterBot()),

                "SETMASTERBOT" or
                "SETMASTER" or
                "SM" when access >= EBotUserAccess.Master =>
                    Command.ResponseSetMasterBot(Utilities.GetArgsAsText(args, 1, ",")),

                "GETEXCLUDELIST" or
                "GETEXCLUDE" or
                "GE" when access >= EBotUserAccess.Master =>
                    Task.FromResult(Command.ResponseGetExcludeList()),

                "SETEXCLUDELIST" or
                "SETEXCLUDE" or
                "SE" when access >= EBotUserAccess.Master =>
                    Command.ResponseSetExcludeList(Utilities.GetArgsAsText(args, 1, ",")),

                //获取卡牌信息
                "FULLSETLIST" or
                "FSL" when access >= EBotUserAccess.Master && argLength % 2 != 0 =>
                    Command.ResponseFullSetList(Utilities.GetArgsAsText(args, 1, ","), false),

                "FULLSETLISTFOIL" or
                "FSLF" when access >= EBotUserAccess.Master && argLength % 2 != 0 =>
                    Command.ResponseFullSetList(Utilities.GetArgsAsText(args, 1, ","), true),

                //获取指定游戏卡牌套数
                "FULLSET" or
                "FS" when access >= EBotUserAccess.Master =>
                    Command.ResponseFullSetCountOfGame(Utilities.GetArgsAsText(args, 1, ","), false),

                "FULLSETFOIL" or
                "FSF" when access >= EBotUserAccess.Master =>
                    Command.ResponseFullSetCountOfGame(Utilities.GetArgsAsText(args, 1, ","), true),

                //发送套卡给机器人
                "SENDCARDSETBOT" or
                "SCSB" when access >= EBotUserAccess.Master && argLength == 4 =>
                    Command.ResponseSendCardSetBot(args[1], args[2], args[3], autoConfirm, false),

                //发送套卡给交易链接
                "SENDCARDSET" or
                "SCS" when access >= EBotUserAccess.Master && argLength == 4 =>
                    Command.ResponseSendCardSet(args[1], args[2], args[3], autoConfirm, false),

                //发送闪卡套卡给机器人
                "SENDCARDSETBOTFOIL" or
                "SCSBF" when access >= EBotUserAccess.Master && argLength == 4 =>
                    Command.ResponseSendCardSetBot(args[1], args[2], args[3], autoConfirm, true),

                //发送闪卡套卡给交易链接
                "SENDCARDSETFOIL" or
                "SCSF" when access >= EBotUserAccess.Master && argLength == 4 =>
                    Command.ResponseSendCardSet(args[1], args[2], args[3], autoConfirm, true),

                //发送宝珠给机器人
                "SENDGEMSBOT" or
                "SGB" when access >= EBotUserAccess.Master && argLength == 3 =>
                    Command.ResponseSendGemsBot(args[1], args[2], autoConfirm),

                //发送宝珠给交易链接
                "SENDGEMS" or
                "SG" when access >= EBotUserAccess.Master && argLength == 3 =>
                    Command.ResponseSendGems(args[1], args[2], autoConfirm),

                //发送成套卡牌
                "SENDLEVELUP" or
                "SLU" when argLength == 3 && access >= EBotUserAccess.Master =>
                    Command.ResponseSendLevelUpTrade(args[1], args[2], autoConfirm),

                "SENDLEVELUPSET" or
                "SLUS" when argLength == 3 && access >= EBotUserAccess.Master =>
                    Command.ResponseSendLevelUpTradeSet(args[1], args[2], autoConfirm),

                //重新加载库存
                "RELOADCACHE" when access >= EBotUserAccess.Operator =>
                    Command.ResponseReloadCache(),

                //清除库存缓存
                "CLEARCACHE" when access >= EBotUserAccess.Master =>
                    Command.ResponseClearCache(),

                //转移库存
                "TRANSFEREX" when access >= EBotUserAccess.Operator && argLength == 3 =>
                    Command.ResponseTransferEx(bot, args[1], args[2], autoConfirm),

                "TRANSFEREX^" when access >= EBotUserAccess.Operator && argLength == 4 =>
                    Command.ResponseTransferEx(bot, args[1], args[2], args[3], autoConfirm),

                _ => null
            }
        };
    }
}