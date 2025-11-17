using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using ProductivityAPI.Services;

namespace ProductivityAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class PLCController : ControllerBase
    {
        private readonly IPLCService _plcService;
        private readonly ILogger<PLCController> _logger;

        public PLCController(IPLCService plcService, ILogger<PLCController> logger)
        {
            _plcService = plcService;
            _logger = logger;
        }

        [HttpGet("status")]
        public async Task<IActionResult> GetConnectionStatus()
        {
            var isConnected = await _plcService.IsConnectedAsync();
            return Ok(new { IsConnected = isConnected });
        }

        [HttpGet("machines")]
        public async Task<IActionResult> GetAllMachinesStatus()
        {
            var machines = await _plcService.GetAllMachinesStatusAsync();
            return Ok(machines);
        }

        [HttpGet("machines/{machineId}")]
        public async Task<IActionResult> GetMachineStatus(int machineId)
        {
            var machine = await _plcService.GetMachineStatusAsync(machineId);
            return Ok(machine);
        }

        [HttpPost("machines/{machineId}/start")]
        public async Task<IActionResult> StartMachine(int machineId)
        {
            var result = await _plcService.StartMachineAsync(machineId);
            return result ? Ok(new { Message = $"Makine {machineId} başlatma komutu gönderildi" })
                          : BadRequest(new { Error = $"Makine {machineId} başlatılamadı" });
        }

        [HttpPost("machines/{machineId}/stop")]
        public async Task<IActionResult> StopMachine(int machineId)
        {
            var result = await _plcService.StopMachineAsync(machineId);
            return result ? Ok(new { Message = $"Makine {machineId} durdurma komutu gönderildi" })
                          : BadRequest(new { Error = $"Makine {machineId} durdurulamadı" });
        }

        public class SetSpeedRequest { public int Rpm { get; set; } }

        [HttpPost("machines/{machineId}/speed")]
        public async Task<IActionResult> SetSpeed(int machineId, [FromBody] SetSpeedRequest request)
        {
            var ok = await _plcService.SetSpeedAsync(machineId, request.Rpm);
            return ok ? Ok(new { Message = $"Makine {machineId} hız {request.Rpm} rpm yazıldı" })
                      : BadRequest(new { Error = "Hız yazma başarısız" });
        }

        [HttpPost("disconnect")]
        public async Task<IActionResult> Disconnect()
        {
            await _plcService.DisconnectAsync();
            return Ok(new { Message = "PLC bağlantısı kapatıldı" });
        }

        [HttpPost("unlock/{machineId}")]
        public async Task<IActionResult> UnlockMachine(int machineId)
        {
            var result = await _plcService.UnlockMachineAsync(machineId);
            return result ? Ok(new { Message = $"Makine {machineId} kilidi açıldı" })
                          : BadRequest(new { Error = $"Makine {machineId} kilidi açılamadı" });
        }
    }
}
