using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Configuration;
using ProductivityAPI.Services;
using S7.Net;
using ProductivityAPI.Data;

namespace ProductivityAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class PLCController : ControllerBase
    {
        private readonly ProductivityDbContext _dbContext;
        private readonly IPLCService _plcService;
        private readonly ILogger<PLCController> _logger;
        private readonly IConfiguration _configuration;

        public PLCController(
        ProductivityDbContext dbContext,
        IPLCService plcService,
        ILogger<PLCController> logger,
        IConfiguration configuration)
        {
        _dbContext = dbContext;
        _plcService = plcService;
        _logger = logger;
        _configuration = configuration;
        }
        
        [HttpPost("set-machine-lock")]
        public async Task<IActionResult> SetMachineLock([FromQuery] int machineId, [FromQuery] bool value)
        {
            var machine = await _dbContext.Machines.FindAsync(machineId);
            if (machine == null || string.IsNullOrEmpty(machine.PLCFaultBitAddress) || string.IsNullOrEmpty(machine.PLCIpAddress))
                return NotFound("Makine veya PLC adresi bulunamadı.");

            try
            {
                var plc = new Plc(
                    CpuType.S7300,
                    machine.PLCIpAddress,
                    (short)(machine.PLCRack ?? 0),
                    (short)(machine.PLCSlot ?? 2)
                );
                plc.Open();
                plc.Write(machine.PLCFaultBitAddress, value); // value=true: kilitli, value=false: kilit açık
                plc.Close();
                return Ok($"Makine kilit durumu güncellendi: {(value ? "Kilitli" : "Açık")}");
            }
            catch (Exception ex)
            {
                return StatusCode(500, $"PLC yazma hatası: {ex.Message}");
            }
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
                          : BadRequest(new { Error = $"Makine {machineId} başlatılamadı. Duruş sebebi seçilmemiş olabilir." });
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

        [HttpPost("test-connection")]
        public async Task<IActionResult> TestConnection([FromQuery] string? ipAddress = null, [FromQuery] short? rack = null, [FromQuery] short? slot = null)
        {
            try
            {
                var ip = ipAddress ?? _configuration["PLC:DefaultIpAddress"] ?? "10.16.3.81";
                var r = rack ?? short.Parse(_configuration["PLC:DefaultRack"] ?? "0");
                var s = slot ?? short.Parse(_configuration["PLC:DefaultSlot"] ?? "1");
                var mockEnabled = bool.TryParse(_configuration["PLC:MockEnabled"], out var mock) ? mock : true;

                if (mockEnabled)
                {
                    return Ok(new 
                    { 
                        Success = true, 
                        Message = "Mock modda çalışıyor - gerçek PLC bağlantısı test edilemez",
                        IP = ip,
                        Rack = r,
                        Slot = s,
                        MockEnabled = true
                    });
                }

                _logger.LogInformation($"PLC bağlantısı test ediliyor: {ip}:{r}:{s}");

                // PLC bağlantısını test et
                Plc? plc = null;
                try
                {
                    plc = new Plc(CpuType.S71200, ip, r, s);
                    plc.Open();
                    
                    var isConnected = plc.IsConnected;
                    plc.Close();

                    return Ok(new 
                    { 
                        Success = isConnected, 
                        Message = isConnected ? "PLC bağlantısı başarılı!" : "PLC bağlantısı başarısız",
                        IP = ip,
                        Rack = r,
                        Slot = s,
                        IsConnected = isConnected,
                        MockEnabled = false
                    });
                }
                catch (Exception ex)
                {
                    if (plc != null)
                    {
                        try { plc.Close(); } catch { }
                    }

                    _logger.LogError(ex, $"PLC bağlantı hatası: {ip}");
                    return BadRequest(new 
                    { 
                        Success = false, 
                        Message = $"PLC bağlantısı başarısız: {ex.Message}",
                        IP = ip,
                        Rack = r,
                        Slot = s,
                        Error = ex.Message,
                        MockEnabled = false
                    });
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "PLC test bağlantısı hatası");
                return StatusCode(500, new { Success = false, Message = $"Hata: {ex.Message}", Error = ex.ToString() });
            }
        }
    }
}
