namespace NLBE_Bot.Interfaces;

using NLBE_Bot.Models;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Models;

internal interface ITournamentService
{
	public Task GenerateLogMessage(IDiscordMessage message, IDiscordChannel toernooiAanmeldenChannel, ulong userID, string emojiAsEmoji);

	/// <summary>
	/// Logs the sign-ups on the latest announcements of the bot that are missing from the log (made while the bot was offline or events were ignored).
	/// </summary>
	/// <returns>How many sign-ups were logged.</returns>
	public Task<int> CatchUpSignUps(IDiscordGuild guild);

	public Task<List<WotbTournamentInfo>> InitialiseTournaments(bool all);

	public Task ShowTournamentInfo(IDiscordChannel channel, WotbTournamentInfo tournament, string titel);

	public Task<List<Tier>?> ReadTeams(IDiscordChannel channel, IDiscordMember member, string guildName, string[] parameters_as_in_hoeveelste_team);

	public Task<List<Tuple<ulong, string>>> GetIndividualParticipants(List<Tier> teams, IDiscordGuild guild);

	public bool CheckIfAllWithinRange(string[] tiers, int min, int max);

	public Task<List<string>?> GetMentions(List<Tuple<ulong, string>> memberList, ulong guildID);
}
