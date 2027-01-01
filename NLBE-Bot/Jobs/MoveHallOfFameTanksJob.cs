namespace NLBE_Bot.Jobs;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NLBE_Bot.Configuration;
using NLBE_Bot.Helpers;
using NLBE_Bot.Interfaces;
using NLBE_Bot.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;

/// <summary>
/// Moves the tanks of the Hall of Fame that the game gave another tier to that tier, once a day and when the bot starts, and reports
/// it in Bot Notifications. Nobody confirms these moves, so it only moves a tank whose tier is certain, and at most
/// <see cref="MaxTanksPerRun"/> tanks; the others are reported for <c>nlbe updatehof</c>. A problem is reported once
/// (<see cref="IBotState.ReportedHofTierProblems"/>), until it changes.
/// </summary>
internal class MoveHallOfFameTanksJob(IHallOfFameService hallOfFameService, IVehiclesRepository vehiclesRepository, IBlitzKitRepository blitzKitRepository,
									  IOptions<BotOptions> options, IBotState botState, ILogger<MoveHallOfFameTanksJob> logger) : IMoveHallOfFameTanksJob
{
	/// <summary>
	/// The game changes the tier of a few tanks at a time. More at once can also mean that the tank data is wrong.
	/// </summary>
	internal const int MaxTanksPerRun = 5;

	/// <summary>
	/// The BlitzKit definitions are downloaded every day, and every hour when that fails, so older ones mean a day of failures.
	/// </summary>
	internal static readonly TimeSpan MaxTankDataAge = TimeSpan.FromDays(2);

	private const char Separator = ';';
	private static readonly TimeSpan RetryDelay = TimeSpan.FromHours(1);

	private readonly IHallOfFameService _hallOfFameService = hallOfFameService ?? throw new ArgumentNullException(nameof(hallOfFameService));
	private readonly IVehiclesRepository _vehiclesRepository = vehiclesRepository ?? throw new ArgumentNullException(nameof(vehiclesRepository));
	private readonly IBlitzKitRepository _blitzKitRepository = blitzKitRepository ?? throw new ArgumentNullException(nameof(blitzKitRepository));
	private readonly BotOptions _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
	private readonly IBotState _botState = botState ?? throw new ArgumentNullException(nameof(botState));
	private readonly ILogger<MoveHallOfFameTanksJob> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

	/// <summary>
	/// The messages that still have to be posted, oldest first.
	/// </summary>
	private readonly List<Report> _unposted = [];

	private DateTime _nextRun = DateTime.MinValue;
	private bool _isTankDataFailureLogged;
	private bool _isPostFailureLogged;

	/// <param name="ProblemId">Identifies the problem the message is about, or <c>null</c> when it is about moved tanks.</param>
	/// <param name="IsLast">Whether this is the last message about the problem.</param>
	private sealed record Report(MessageSeverity Severity, string Text, string? ProblemId, bool IsLast);

	public async Task Execute(IDiscordGuild guild, DateTime now)
	{
		if (now >= _nextRun)
		{
			// Set first, so a failure is not repeated on every heartbeat.
			_nextRun = now + RetryDelay;

			if (await LoadTanks(now) is { } vehicles)
			{
				HofTierCheckResult result = await _hallOfFameService.MoveTanksToCurrentTier(guild, vehicles, MaxTanksPerRun);
				_nextRun = now.Date.AddDays(1);
				AddReports(result);
			}
		}

		await PostReports(guild);
	}

	/// <summary>
	/// All tanks with their tiers, or null when the data is missing, incomplete or old. <c>BlitzKitRepository</c> keeps using its saved
	/// copy when BlitzKit cannot be reached, so the age of that copy counts.
	/// </summary>
	private async Task<IReadOnlyCollection<WotbVehicle>?> LoadTanks(DateTime now)
	{
		Exception? exception = null;
		Dictionary<string, WotbVehicle> vehicles = [];

		try
		{
			vehicles = await _vehiclesRepository.GetAllAsync() ?? [];
		}
		catch (Exception ex)
		{
			exception = ex;
		}

		// BlitzKit has about 200 of the 700 tanks that Wargaming does not have, so normally most tanks are in both.
		int inBoth = vehicles.Values.Count(vehicle => vehicle.WargamingTier != null && vehicle.BlitzKitTier != null);
		DateTimeOffset? loadedAt = _blitzKitRepository.LoadedAt;
		TimeSpan? age = new DateTimeOffset(now) - loadedAt;

		if (inBoth > 0 && inBoth * 2 >= vehicles.Count && age >= TimeSpan.Zero && age <= MaxTankDataAge)
		{
			_isTankDataFailureLogged = false;
			return vehicles.Values;
		}

		_logger.Log(_isTankDataFailureLogged ? LogLevel.Debug : LogLevel.Warning, exception,
			"The tiers of the tanks in the Hall of Fame were not checked: the tank data is missing, incomplete or old ({TankCount} tanks, {InBothCount} in both Wargaming and BlitzKit, BlitzKit data of {LoadedAt:u}). It is tried again every hour.",
			vehicles.Count, inBoth, loadedAt);
		_isTankDataFailureLogged = true;
		return null;
	}

	/// <summary>
	/// Prepares the messages about the result. Problems that were reported before are left out, and problems that are solved are forgotten.
	/// </summary>
	private void AddReports(HofTierCheckResult result)
	{
		_unposted.RemoveAll(report => report.ProblemId != null); // Not up to date any more.
		_unposted.AddRange(HofTierText.Moved(result).Select(text => new Report(MessageSeverity.Information, text, ProblemId: null, IsLast: false)));

		(MessageSeverity Severity, IReadOnlyList<string> Texts, string Id)[] problems = [.. new[]
			{
				(Severity: MessageSeverity.Warning, Texts: HofTierText.NotMoved(result, MaxTanksPerRun)),
				(Severity: MessageSeverity.Error, Texts: HofTierText.Failed(result))
			}
			.Where(problem => problem.Texts.Count > 0)
			.Select(problem => (problem.Severity, problem.Texts, GetId(problem.Texts)))];
		string[] reported = [.. ReadReportedProblems().Intersect(problems.Select(problem => problem.Id))];
		SaveReportedProblems(reported);

		foreach ((MessageSeverity severity, IReadOnlyList<string> texts, string id) in problems.Where(problem => !reported.Contains(problem.Id)))
		{
			_unposted.AddRange(texts.Select((text, index) => new Report(severity, text, id, index == texts.Count - 1)));
			_logger.LogWarning("Tier check of the Hall of Fame: {Status}, {NotMovedCount} tank(s) not moved and {FailedCount} move(s) failed.",
				result.Status, result.NotMoved.Count, result.FailedMoves.Count);
		}
	}

	/// <summary>
	/// Posts the messages in Bot Notifications. What cannot be posted is tried again on the next heartbeat; that is logged once.
	/// </summary>
	private async Task PostReports(IDiscordGuild guild)
	{
		while (_unposted.Count > 0)
		{
			Report report = _unposted[0];

			if (!await Post(guild, report))
			{
				return;
			}

			_unposted.RemoveAt(0);

			if (report is { ProblemId: { } id, IsLast: true })
			{
				SaveReportedProblems([.. ReadReportedProblems(), id]);
			}
		}
	}

	private async Task<bool> Post(IDiscordGuild guild, Report report)
	{
		Exception? failure = null;

		if (guild.GetChannel(_options.ChannelIds.BotNotifications) is { } channel)
		{
			try
			{
				await channel.SendMessageAsync(MessageStyle.CreateEmbed(report.Severity, report.Text));
				_isPostFailureLogged = false;
				return true;
			}
			catch (Exception ex)
			{
				failure = ex;
			}
		}

		if (!_isPostFailureLogged)
		{
			_isPostFailureLogged = true;
			_logger.LogWarning(failure, "The tier check of the Hall of Fame is not reported yet: the Bot Notifications channel {ChannelId} is missing or the message could not be posted; it is tried again on a later heartbeat.",
				_options.ChannelIds.BotNotifications);
		}

		return false;
	}

	private string[] ReadReportedProblems()
	{
		return _botState.ReportedHofTierProblems?.Split(Separator) ?? [];
	}

	private void SaveReportedProblems(string[] ids)
	{
		string? value = ids.Length > 0 ? string.Join(Separator, ids) : null;

		if (value != _botState.ReportedHofTierProblems)
		{
			_botState.ReportedHofTierProblems = value;
		}
	}

	private static string GetId(IReadOnlyList<string> texts)
	{
		return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', texts))));
	}
}
