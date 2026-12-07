namespace NLBE_Bot.Tests.Helpers;

using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NLBE_Bot.Helpers;
using NSubstitute;
using RichardSzalay.MockHttp;

[TestClass()]
public class PublicIpAddressTests
{
	private ILogger<PublicIpAddress>? _loggerMock;

	[TestInitialize]
	public void Setup()
	{
		_loggerMock = Substitute.For<ILogger<PublicIpAddress>>();
	}

	[TestMethod]
	public async Task GetPublicIpAddressAsync_ReturnsIp_WhenApiReturnsValidJson()
	{
		// Arrange.
		MockHttpMessageHandler mockHttp = new();
		mockHttp.When("https://api.ipify.org*").Respond("application/json", "{\"ip\":\"1.2.3.4\"}");
		HttpClient client = new(mockHttp);
		PublicIpAddress publicIpAddress = new(client, _loggerMock!);

		// Act.
		string result = await publicIpAddress.GetPublicIpAddressAsync();

		// Assert.
		Assert.AreEqual("1.2.3.4", result);
	}

	[TestMethod]
	public async Task GetPublicIpAddressAsync_ReturnsEmptyAndLogsWarning_OnException()
	{
		// Arrange.
		HttpRequestException exception = new("Network error");
		MockHttpMessageHandler mockHttp = new();
		mockHttp.When("https://api.ipify.org*").Throw(exception);
		HttpClient client = new(mockHttp);
		PublicIpAddress publicIpAddress = new(client, _loggerMock!);

		// Act.
		string result = await publicIpAddress.GetPublicIpAddressAsync();

		// Assert.
		Assert.AreEqual(string.Empty, result);
		_loggerMock!.Received(1).Log(
			LogLevel.Warning,
			Arg.Any<EventId>(),
			Arg.Is<object>(o => o!.ToString()!.Contains("Could not retrieve the public IP address.")),
			exception,
			Arg.Any<Func<object, Exception?, string>>());
	}
}
