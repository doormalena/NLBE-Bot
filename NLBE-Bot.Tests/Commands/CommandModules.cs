namespace NLBE_Bot.Tests.Commands;

using DSharpPlus.CommandsNext;
using DSharpPlus.CommandsNext.Attributes;
using NLBE_Bot.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

/// <summary>
/// Finds every command class of the bot, so that the tests for all commands also cover a new class.
/// </summary>
internal static class CommandModules
{
	public static IReadOnlyList<Type> GetAll()
	{
		return [.. typeof(Bot).Assembly.GetTypes().Where(type => type.IsSubclassOf(typeof(BaseCommandModule)) && !type.IsAbstract)];
	}

	public static IReadOnlyList<MethodInfo> GetCommandMethods()
	{
		return [.. GetAll()
			.SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance))
			.Where(method => method.GetCustomAttribute<CommandAttribute>() != null)];
	}
}
