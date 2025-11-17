using Microsoft.AspNetCore.SignalR;

namespace ProductivityAPI.Hubs
{
    public class ProductivityHub : Hub
    {
        public async Task JoinGroup(string groupName)
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, groupName);
        }

        public async Task LeaveGroup(string groupName)
        {
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, groupName);
        }

        public async Task SendMessage(string message)
        {
            await Clients.All.SendAsync("ReceiveMessage", message);
        }

        public async Task SendMachineStatus(int machineId, string status, DateTime timestamp)
        {
            await Clients.All.SendAsync("MachineStatusChanged", machineId, status, timestamp);
        }

        public async Task SendWorkerStatus(int employeeId, string status, DateTime timestamp)
        {
            await Clients.All.SendAsync("WorkerStatusChanged", employeeId, status, timestamp);
        }

        public async Task SendEfficiencyUpdate(int employeeId, int machineId, double efficiency)
        {
            await Clients.All.SendAsync("EfficiencyUpdated", employeeId, machineId, efficiency);
        }
    }
}
