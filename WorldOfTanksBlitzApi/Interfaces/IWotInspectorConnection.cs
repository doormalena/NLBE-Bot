namespace WorldOfTanksBlitzApi.Interfaces;

using System.Threading.Tasks;

public interface IWotInspectorConnection
{
	public Task<string> UploadReplayAsync(string relativeUrl, string fileName, byte[] fileContent, string title);

	/// <summary>
	/// Gets a replay that is already on WotInspector. Throws an <see cref="System.Net.Http.HttpRequestException"/> with status 404 when it is not.
	/// </summary>
	public Task<string> GetReplayAsync(string relativeUrl, string replayId);
}
