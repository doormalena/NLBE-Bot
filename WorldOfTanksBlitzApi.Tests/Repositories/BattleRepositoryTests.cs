namespace WorldOfTanksBlitzApi.Tests.Repositories;

using Microsoft.VisualStudio.TestTools.UnitTesting;
using NSubstitute;
using System.Threading.Tasks;
using WorldOfTanksBlitzApi.Interfaces;
using WorldOfTanksBlitzApi.Models;
using WorldOfTanksBlitzApi.Repositories;

[TestClass]
public class BattleRepositoryTests
{
	private IWotInspectorConnection? _mockConnection;
	private BattleRepository? _repository;

	[TestInitialize]
	public void Setup()
	{
		_mockConnection = Substitute.For<IWotInspectorConnection>();
		_repository = new BattleRepository(_mockConnection);
	}

	[TestMethod]
	public async Task GetBattle_ReturnsBattle_WhenApiReturnsValidData()
	{
		// Arrange.
		string fileName = "replay.wotbreplay";
		byte[] fileContent = [1, 2, 3];
		string title = "Test Battle";

		string json = """
        {"id":"833246b4e310af8087f9bafd38f539f5","map_id":23,"battle_duration":258.0,"title":"Test Battle","player_name":"Player1","protagonist":581820416,"vehicle_descr":10033,"mastery_badge":4,"exp_base":1340,"enemies_spotted":3,"enemies_destroyed":3,"damage_assisted":1052,"damage_made":2765,"details_url":"https://replays.wotinspector.com/en/view/833246b4e310af8087f9bafd38f539f5","download_url":"https://replays.wotinspector.com/download/833246b4e310af8087f9bafd38f539f5","game_version":{"name":"11.12.0","package":"blitz11.9","vehicles":"blitz11.12.0"},"arena_unique_id":"580965027998101816","download_count":1,"data_version":12,"private":false,"private_clan":false,"battle_start_time":"2025-09-09T18:26:04Z","upload_time":"2025-09-09T18:31:09Z","allies":[595694208,582399725,685166925,517997802,533556521,581820416,573916055],"enemies":[554642310,532936590,602858064,561184066,552370518,676703645,586128177],"protagonist_clan":500000865,"protagonist_team":1,"battle_result":1,"credits_base":19426,"tags":[2],"battle_type":1,"room_type":1,"winner_team":1,"finish_reason":6,"players_data":[{"team":1,"name":"waboeboe","entity_id":138750461,"dbid":517997802,"clanid":865,"clan_tag":"NLBE","hitpoints_left":1588,"credits":47793,"exp":1243,"shots_made":12,"shots_hit":10,"shots_splash":3,"shots_pen":10,"damage_made":3258,"damage_received":462,"damage_assisted":313,"damage_assisted_track":0,"hits_received":4,"hits_bounced":1,"hits_splash":0,"hits_pen":3,"enemies_spotted":3,"enemies_damaged":4,"enemies_destroyed":4,"time_alive":245,"distance_travelled":880,"killed_by":0,"base_capture_points":0,"base_defend_points":0,"exp_for_damage":549,"exp_for_assist":22,"exp_team_bonus":471,"wp_points_earned":140,"wp_points_stolen":140,"hero_bonus_credits":0,"hero_bonus_exp":0,"death_reason":-1,"achievements":{"407":2,"475":127,"454":26,"411":1,"455":6,"467":491,"401":262,"413":30,"403":1},"vehicle_descr":25089,"turret_id":262403,"gun_id":265476,"chassis_id":262914,"squad_index":1,"damage_blocked":1200},{"team":2,"name":"martinmoefoe","entity_id":138750467,"dbid":532936590,"clanid":0,"clan_tag":"","hitpoints_left":0,"credits":4592,"exp":279,"shots_made":6,"shots_hit":3,"shots_splash":1,"shots_pen":1,"damage_made":605,"damage_received":1456,"damage_assisted":0,"damage_assisted_track":0,"hits_received":5,"hits_bounced":1,"hits_splash":0,"hits_pen":4,"enemies_spotted":0,"enemies_damaged":2,"enemies_destroyed":0,"time_alive":162,"distance_travelled":713,"killed_by":138750473,"base_capture_points":0,"base_defend_points":0,"exp_for_damage":56,"exp_for_assist":0,"exp_team_bonus":188,"wp_points_earned":0,"wp_points_stolen":0,"hero_bonus_credits":0,"hero_bonus_exp":0,"death_reason":2,"achievements":{"411":0,"403":0},"vehicle_descr":1585,"turret_id":2355,"gun_id":2356,"chassis_id":2354,"squad_index":0,"damage_blocked":330},{"team":1,"name":"abres_ahperes","entity_id":138750471,"dbid":533556521,"clanid":880790,"clan_tag":"FICKO","hitpoints_left":0,"credits":40294,"exp":840,"shots_made":6,"shots_hit":5,"shots_splash":0,"shots_pen":4,"damage_made":1241,"damage_received":1750,"damage_assisted":494,"damage_assisted_track":0,"hits_received":6,"hits_bounced":0,"hits_splash":0,"hits_pen":6,"enemies_spotted":0,"enemies_damaged":1,"enemies_destroyed":0,"time_alive":125,"distance_travelled":420,"killed_by":138750460,"base_capture_points":0,"base_defend_points":0,"exp_for_damage":189,"exp_for_assist":34,"exp_team_bonus":471,"wp_points_earned":0,"wp_points_stolen":0,"hero_bonus_credits":0,"hero_bonus_exp":0,"death_reason":0,"achievements":{"411":4,"476":120,"403":5},"vehicle_descr":4737,"turret_id":7299,"gun_id":7044,"chassis_id":7554,"squad_index":0,"damage_blocked":640},{"team":2,"name":"TjmonHunchak","entity_id":138750463,"dbid":552370518,"clanid":219827,"clan_tag":"PKHYA","hitpoints_left":0,"credits":15247,"exp":508,"shots_made":10,"shots_hit":8,"shots_splash":2,"shots_pen":7,"damage_made":2255,"damage_received":1456,"damage_assisted":0,"damage_assisted_track":0,"hits_received":5,"hits_bounced":0,"hits_splash":0,"hits_pen":5,"enemies_spotted":2,"enemies_damaged":5,"enemies_destroyed":1,"time_alive":240,"distance_travelled":818,"killed_by":138750461,"base_capture_points":0,"base_defend_points":0,"exp_for_damage":228,"exp_for_assist":0,"exp_team_bonus":188,"wp_points_earned":0,"wp_points_stolen":0,"hero_bonus_credits":0,"hero_bonus_exp":0,"death_reason":0,"achievements":{"411":0,"407":0,"403":0},"vehicle_descr":19073,"turret_id":27779,"gun_id":32388,"chassis_id":29314,"squad_index":0,"damage_blocked":0},{"team":2,"name":"_Phantom_85","entity_id":138750470,"dbid":554642310,"clanid":239236,"clan_tag":"REDKA","hitpoints_left":0,"credits":30411,"exp":499,"shots_made":10,"shots_hit":9,"shots_splash":0,"shots_pen":8,"damage_made":2519,"damage_received":2050,"damage_assisted":149,"damage_assisted_track":0,"hits_received":6,"hits_bounced":0,"hits_splash":0,"hits_pen":6,"enemies_spotted":2,"enemies_damaged":4,"enemies_destroyed":0,"time_alive":210,"distance_travelled":800,"killed_by":138750461,"base_capture_points":0,"base_defend_points":0,"exp_for_damage":206,"exp_for_assist":6,"exp_team_bonus":188,"wp_points_earned":0,"wp_points_stolen":0,"hero_bonus_credits":0,"hero_bonus_exp":0,"death_reason":0,"achievements":{"403":1},"vehicle_descr":25089,"turret_id":262403,"gun_id":265476,"chassis_id":262914,"squad_index":1,"damage_blocked":350},{"team":2,"name":"CrazzyFrazz","entity_id":138750472,"dbid":561184066,"clanid":36004,"clan_tag":"ELMEN","hitpoints_left":0,"credits":12939,"exp":433,"shots_made":9,"shots_hit":5,"shots_splash":0,"shots_pen":3,"damage_made":527,"damage_received":1872,"damage_assisted":0,"damage_assisted_track":0,"hits_received":7,"hits_bounced":2,"hits_splash":0,"hits_pen":5,"enemies_spotted":1,"enemies_damaged":3,"enemies_destroyed":3,"time_alive":216,"distance_travelled":863,"killed_by":138750461,"base_capture_points":0,"base_defend_points":0,"exp_for_damage":142,"exp_for_assist":0,"exp_team_bonus":188,"wp_points_earned":70,"wp_points_stolen":70,"hero_bonus_credits":0,"hero_bonus_exp":0,"death_reason":0,"achievements":{"405":0,"407":0,"402":1423,"403":1},"vehicle_descr":7217,"turret_id":11827,"gun_id":564,"chassis_id":11826,"squad_index":0,"damage_blocked":590},{"team":1,"name":"Player0815_warrior","entity_id":138750464,"dbid":573916055,"clanid":137524,"clan_tag":"SS0","hitpoints_left":0,"credits":28864,"exp":735,"shots_made":9,"shots_hit":7,"shots_splash":0,"shots_pen":4,"damage_made":719,"damage_received":1508,"damage_assisted":351,"damage_assisted_track":0,"hits_received":9,"hits_bounced":3,"hits_splash":0,"hits_pen":6,"enemies_spotted":0,"enemies_damaged":1,"enemies_destroyed":0,"time_alive":177,"distance_travelled":1075,"killed_by":138750472,"base_capture_points":0,"base_defend_points":0,"exp_for_damage":100,"exp_for_assist":20,"exp_team_bonus":471,"wp_points_earned":0,"wp_points_stolen":0,"hero_bonus_credits":0,"hero_bonus_exp":0,"death_reason":0,"achievements":{"403":0},"vehicle_descr":19025,"turret_id":260691,"gun_id":261972,"chassis_id":261202,"squad_index":0,"damage_blocked":780},{"team":1,"name":"Kqb658kbgy","entity_id":138750473,"dbid":581820416,"clanid":865,"clan_tag":"NLBE","hitpoints_left":1233,"credits":19426,"exp":1340,"shots_made":16,"shots_hit":12,"shots_splash":1,"shots_pen":10,"damage_made":2765,"damage_received":431,"damage_assisted":1052,"damage_assisted_track":0,"hits_received":1,"hits_bounced":0,"hits_splash":0,"hits_pen":1,"enemies_spotted":3,"enemies_damaged":4,"enemies_destroyed":3,"time_alive":245,"distance_travelled":1074,"killed_by":0,"base_capture_points":0,"base_defend_points":0,"exp_for_damage":449,"exp_for_assist":72,"exp_team_bonus":471,"wp_points_earned":740,"wp_points_stolen":100,"hero_bonus_credits":0,"hero_bonus_exp":0,"death_reason":-1,"achievements":{"407":1,"454":1,"411":1,"455":1,"467":1,"468":4,"403":2,"448":2},"vehicle_descr":10033,"turret_id":14643,"gun_id":15924,"chassis_id":15922,"squad_index":1,"damage_blocked":0},{"team":1,"name":"Sergeymoroz","entity_id":138750468,"dbid":582399725,"clanid":950534,"clan_tag":"VP09","hitpoints_left":0,"credits":46040,"exp":895,"shots_made":8,"shots_hit":8,"shots_splash":0,"shots_pen":8,"damage_made":2099,"damage_received":1456,"damage_assisted":157,"damage_assisted_track":413,"hits_received":5,"hits_bounced":1,"hits_splash":0,"hits_pen":4,"enemies_spotted":0,"enemies_damaged":5,"enemies_destroyed":0,"time_alive":144,"distance_travelled":298,"killed_by":138750472,"base_capture_points":0,"base_defend_points":0,"exp_for_damage":260,"exp_for_assist":33,"exp_team_bonus":495,"wp_points_earned":0,"wp_points_stolen":0,"hero_bonus_credits":0,"hero_bonus_exp":0,"death_reason":0,"achievements":{"476":87,"411":13,"401":13,"403":13,"418":4},"vehicle_descr":55313,"turret_id":21523,"gun_id":15892,"chassis_id":26130,"squad_index":0,"damage_blocked":430},{"team":2,"name":"Igordare","entity_id":138750465,"dbid":586128177,"clanid":255773,"clan_tag":"CUVAS","hitpoints_left":0,"credits":0,"exp":0,"shots_made":4,"shots_hit":2,"shots_splash":0,"shots_pen":0,"damage_made":0,"damage_received":2255,"damage_assisted":0,"damage_assisted_track":0,"hits_received":8,"hits_bounced":0,"hits_splash":0,"hits_pen":8,"enemies_spotted":1,"enemies_damaged":0,"enemies_destroyed":0,"time_alive":140,"distance_travelled":457,"killed_by":138750473,"base_capture_points":0,"base_defend_points":0,"exp_for_damage":0,"exp_for_assist":0,"exp_team_bonus":188,"wp_points_earned":0,"wp_points_stolen":0,"hero_bonus_credits":0,"hero_bonus_exp":0,"death_reason":0,"achievements":{"411":0,"407":0,"403":0},"vehicle_descr":4433,"turret_id":9811,"gun_id":7508,"chassis_id":10322,"squad_index":0,"damage_blocked":350},{"team":1,"name":"ditan4846","entity_id":138750469,"dbid":595694208,"clanid":212041,"clan_tag":"DNO-","hitpoints_left":0,"credits":14697,"exp":955,"shots_made":7,"shots_hit":5,"shots_splash":0,"shots_pen":4,"damage_made":1611,"damage_received":1350,"damage_assisted":527,"damage_assisted_track":0,"hits_received":12,"hits_bounced":8,"hits_splash":0,"hits_pen":4,"enemies_spotted":0,"enemies_damaged":4,"enemies_destroyed":0,"time_alive":215,"distance_travelled":821,"killed_by":138750463,"base_capture_points":0,"base_defend_points":0,"exp_for_damage":232,"exp_for_assist":38,"exp_team_bonus":495,"wp_points_earned":0,"wp_points_stolen":0,"hero_bonus_credits":0,"hero_bonus_exp":0,"death_reason":0,"achievements":{"476":22,"411":2,"407":0,"403":2,"409":0},"vehicle_descr":10881,"turret_id":16003,"gun_id":15748,"chassis_id":16258,"squad_index":0,"damage_blocked":2360},{"team":2,"name":"Oleg777cc","entity_id":138750462,"dbid":602858064,"clanid":235996,"clan_tag":"SHT_","hitpoints_left":0,"credits":15071,"exp":377,"shots_made":8,"shots_hit":8,"shots_splash":0,"shots_pen":4,"damage_made":721,"damage_received":1450,"damage_assisted":0,"damage_assisted_track":0,"hits_received":11,"hits_bounced":4,"hits_splash":0,"hits_pen":7,"enemies_spotted":1,"enemies_damaged":2,"enemies_destroyed":0,"time_alive":120,"distance_travelled":404,"killed_by":138750473,"base_capture_points":0,"base_defend_points":0,"exp_for_damage":72,"exp_for_assist":0,"exp_team_bonus":188,"wp_points_earned":300,"wp_points_stolen":0,"hero_bonus_credits":0,"hero_bonus_exp":0,"death_reason":0,"achievements":{"411":0,"403":21},"vehicle_descr":19025,"turret_id":260691,"gun_id":261972,"chassis_id":261202,"squad_index":0,"damage_blocked":410},{"team":2,"name":"mariupol_rammstein","entity_id":138750460,"dbid":676703645,"clanid":239236,"clan_tag":"REDKA","hitpoints_left":0,"credits":9562,"exp":459,"shots_made":6,"shots_hit":5,"shots_splash":0,"shots_pen":5,"damage_made":1980,"damage_received":1800,"damage_assisted":0,"damage_assisted_track":351,"hits_received":6,"hits_bounced":0,"hits_splash":0,"hits_pen":6,"enemies_spotted":0,"enemies_damaged":3,"enemies_destroyed":1,"time_alive":157,"distance_travelled":797,"killed_by":138750461,"base_capture_points":0,"base_defend_points":0,"exp_for_damage":188,"exp_for_assist":13,"exp_team_bonus":188,"wp_points_earned":0,"wp_points_stolen":0,"hero_bonus_credits":0,"hero_bonus_exp":0,"death_reason":0,"achievements":{"411":4,"407":0,"403":4,"409":0},"vehicle_descr":2593,"turret_id":5155,"gun_id":270116,"chassis_id":5410,"squad_index":1,"damage_blocked":0},{"team":1,"name":"passat_tbi","entity_id":138750466,"dbid":685166925,"clanid":175457,"clan_tag":"URON","hitpoints_left":0,"credits":13440,"exp":627,"shots_made":2,"shots_hit":1,"shots_splash":0,"shots_pen":1,"damage_made":646,"damage_received":1650,"damage_assisted":0,"damage_assisted_track":0,"hits_received":4,"hits_bounced":0,"hits_splash":0,"hits_pen":4,"enemies_spotted":1,"enemies_damaged":1,"enemies_destroyed":0,"time_alive":66,"distance_travelled":359,"killed_by":138750472,"base_capture_points":0,"base_defend_points":0,"exp_for_damage":77,"exp_for_assist":0,"exp_team_bonus":471,"wp_points_earned":0,"wp_points_stolen":0,"hero_bonus_credits":0,"hero_bonus_exp":0,"death_reason":0,"achievements":{"403":0},"vehicle_descr":19329,"turret_id":28035,"gun_id":32900,"chassis_id":29570,"squad_index":0,"damage_blocked":0}],"exp_total":9645,"credits_total":118778,"repair_cost":0,"exp_free":300,"exp_free_base":67,"exp_penalty":0,"credits_penalty":0,"credits_contribution_in":0,"credits_contribution_out":0,"camouflage_id":-1}
        """;

		_mockConnection!.UploadReplayAsync(Arg.Any<string>(), fileName, fileContent, title)
			.Returns(Task.FromResult(json));

		// Act.
		WotInspectorBattle? result = await _repository!.GetBattleAsync(fileName, fileContent, title);

		// Assert.
		Assert.IsNotNull(result);
		Assert.AreEqual("Test Battle", result.Title);
		Assert.AreEqual("Player1", result.PlayerName);
		Assert.IsNotNull(result.ProtagonistPlayerData);
	}

	[TestMethod]
	public async Task GetBattle_ThrowsException_WhenConnectionThrows()
	{
		// Arrange.
		string fileName = "replay.wotbreplay";
		byte[] fileContent = [1, 2, 3];
		string title = "Test Battle";

		_mockConnection!.UploadReplayAsync(Arg.Any<string>(), fileName, fileContent, title)
			.Returns<Task<string>>(x => throw new Exception("API error"));

		// Act & Assert.
		await Assert.ThrowsExactlyAsync<Exception>(async () =>
		{
			await _repository!.GetBattleAsync(fileName, fileContent, title);
		});
	}

	[TestMethod]
	public async Task GetBattle_ReadsPlayersData_WhenItIsNestedInTheBattle()
	{
		// Arrange.
		// The current WotInspector format: players_data moved into "battle", protagonist_clan has a region offset.
		const string json = """
			{"id":"064e9e080e5bf819f390d5eca7aeb2dd","player_name":"Player1","protagonist":581820416,"protagonist_clan":500000865,
			 "battle":{"id":1,"chat":[],"shots":[],"properties_json":{},
			  "players_data":[{"name":"Other","dbid":617859408,"clanid":0,"clan_tag":""},{"name":"Player1","dbid":581820416,"clanid":865,"clan_tag":"NLBE"}]}}
			""";
		_mockConnection!.UploadReplayAsync(Arg.Any<string>(), "replay.wotbreplay", Arg.Any<byte[]>(), "title").Returns(json);

		// Act.
		WotInspectorBattle? result = await _repository!.GetBattleAsync("replay.wotbreplay", [1], "title");

		// Assert.
		Assert.IsNotNull(result);
		Assert.HasCount(2, result.PlayersData);
		Assert.IsNotNull(result.ProtagonistPlayerData);
		Assert.AreEqual(865, result.ProtagonistPlayerData.ClanId);
		Assert.AreEqual("NLBE", result.ProtagonistPlayerData.ClanTag);
	}

	[TestMethod]
	[DataRow("""{"id":"abc","protagonist":1}""", DisplayName = "No battle")]
	[DataRow("""{"id":"abc","protagonist":1,"battle":{"chat":[]}}""", DisplayName = "Battle without players")]
	public async Task GetBattle_ReturnsBattleWithoutPlayers_WhenThereIsNoPlayersData(string json)
	{
		// Arrange.
		_mockConnection!.UploadReplayAsync(Arg.Any<string>(), "replay.wotbreplay", Arg.Any<byte[]>(), "title").Returns(json);

		// Act.
		WotInspectorBattle? result = await _repository!.GetBattleAsync("replay.wotbreplay", [1], "title");

		// Assert.
		Assert.IsNotNull(result);
		Assert.IsEmpty(result.PlayersData);
		Assert.IsNull(result.ProtagonistPlayerData);
	}

	[TestMethod]
	public async Task GetBattle_ReturnsNull_WhenTheResponseIsNotAnObject()
	{
		// Arrange.
		_mockConnection!.UploadReplayAsync(Arg.Any<string>(), "replay.wotbreplay", Arg.Any<byte[]>(), "title").Returns("null");

		// Act.
		WotInspectorBattle? result = await _repository!.GetBattleAsync("replay.wotbreplay", [1], "title");

		// Assert.
		Assert.IsNull(result);
	}

	[TestMethod]
	public async Task GetBattleById_ReturnsTheBattle_OfAReplayOnWotInspector()
	{
		// Arrange.
		const string id = "0123456789abcdef0123456789abcdef";
		const string json = """
			{"id":"0123456789abcdef0123456789abcdef","player_name":"Player1","protagonist":1,
			 "battle":{"players_data":[{"name":"Player1","dbid":1,"clanid":865,"clan_tag":"NLBE"}]}}
			""";
		_mockConnection!.GetReplayAsync("/v2/blitz/replays/" + id + "/", id).Returns(json);

		// Act.
		WotInspectorBattle? result = await _repository!.GetBattleByIdAsync(id);

		// Assert.
		Assert.IsNotNull(result);
		Assert.AreEqual(id, result.Id);
		Assert.AreEqual(865, result.ProtagonistPlayerData?.ClanId);
	}
}
