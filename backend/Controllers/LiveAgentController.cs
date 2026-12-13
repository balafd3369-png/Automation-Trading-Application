using Microsoft.AspNetCore.Mvc;

using TradeWithBeast.Authorization;

using TradeWithBeast.Models;

using TradeWithBeast.Services;



namespace TradeWithBeast.Controllers;



/// <summary>Real-money live agent. Admin only; disarm, exit and EOD stay available while the live switch is off.</summary>
[ApiController]

[Route("api/live-agent")]

[AdminAuthorize]

public sealed class LiveAgentController : ControllerBase

{

    private readonly LiveExecutionCoordinator _live;

    public LiveAgentController(LiveExecutionCoordinator live) => _live = live;



    [HttpGet]

    public IActionResult Get() => Ok(_live.Snapshot());



    [HttpPost("arm")]

    [LiveTradingEnabled]

    public IActionResult Arm([FromBody] ArmLiveRequest request) =>

        Ok(_live.Arm(request.Acknowledgement));



    [HttpPost("disarm")]

    public IActionResult Disarm() => Ok(_live.Disarm());



    [HttpPost("arm-zone-auto")]

    [LiveTradingEnabled]

    public IActionResult ArmZoneAuto([FromBody] ArmZoneLiveRequest request) =>

        Ok(_live.ArmZoneAutoLive(request.Acknowledgement, request.Product));



    [HttpPost("confirm")]

    [LiveTradingEnabled]

    public async Task<IActionResult> Confirm(

        [FromBody] ConfirmLiveTradeRequest request,

        CancellationToken ct) =>

        Ok(await _live.ConfirmAsync(request.ProposalId, request.Product, ct));



    [HttpPost("exit")]

    public async Task<IActionResult> Exit(

        [FromBody] LiveTradeActionRequest request,

        CancellationToken ct) =>

        Ok(await _live.EmergencyExitAsync(request.TradeId, ct));



    [HttpPost("eod")]

    public async Task<IActionResult> Eod(

        [FromBody] LiveEodActionRequest request,

        CancellationToken ct) =>

        Ok(await _live.HandleEodAsync(request.TradeId, request.Action, ct));

}

