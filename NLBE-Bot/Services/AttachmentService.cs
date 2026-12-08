namespace NLBE_Bot.Services;

using Microsoft.Extensions.Logging;
using NLBE_Bot.Interfaces;
using System;
using System.Net.Http;
using System.Threading.Tasks;

public class AttachmentService(HttpClient httpClient, ILogger<AttachmentService> logger) : IAttachmentService
{
	private readonly HttpClient _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
	private readonly ILogger<AttachmentService> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

	public async Task<(string FileName, byte[] Content)> DownloadAttachmentAsync(IDiscordAttachment attachment)
	{
		ArgumentNullException.ThrowIfNull(attachment);

		// The URL is signed (?ex=…&is=…&hm=…), so it is neither logged nor used as the file name.
		_logger.LogDebug("Downloading attachment {FileName}.", attachment.FileName);

		byte[] content = await _httpClient.GetByteArrayAsync(attachment.Url);
		return (attachment.FileName, content);
	}
}
