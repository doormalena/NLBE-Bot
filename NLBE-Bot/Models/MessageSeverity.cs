namespace NLBE_Bot.Models;

/// <summary>
/// What a message of the bot in a channel means; <see cref="Helpers.MessageStyle"/> gives each severity its colour and symbol.
/// </summary>
internal enum MessageSeverity
{
	/// <summary>Everything that went normally: results, confirmations, questions, announcements.</summary>
	Information,

	/// <summary>Someone has to do or correct something: wrong input, not found, a refused replay, no access, no answer in time.</summary>
	Warning,

	/// <summary>The bot itself failed, for example because a service could not be reached.</summary>
	Error
}
