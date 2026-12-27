namespace WorldOfTanksBlitzApi.Exceptions;

using System;

/// <summary>
/// WotInspector cannot read this replay, so uploading the same file again gives the same answer.
/// </summary>
public sealed class ReplayNotReadableException(string message) : Exception(message)
{
}
