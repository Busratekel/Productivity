import { io, Socket } from 'socket.io-client';

class SocketService {
  private socket: Socket | null = null;
  private readonly API_URL = 'http://localhost:7001';

  connect(): Socket {
    if (!this.socket) {
      this.socket = io(this.API_URL, {
        transports: ['websocket', 'polling'],
        timeout: 10000,
      });

      this.socket.on('connect', () => {
        console.log('Socket connected:', this.socket?.id);
      });

      this.socket.on('disconnect', () => {
        console.log('Socket disconnected');
      });

      this.socket.on('connect_error', (error) => {
        console.error('Socket connection error:', error);
      });
    }

    return this.socket;
  }

  disconnect(): void {
    if (this.socket) {
      this.socket.disconnect();
      this.socket = null;
    }
  }

  // Real-time event listeners
  onWorkSessionStarted(callback: (data: any) => void): void {
    if (this.socket) {
      this.socket.on('workSessionStarted', callback);
    }
  }

  onWorkSessionEnded(callback: (data: any) => void): void {
    if (this.socket) {
      this.socket.on('workSessionEnded', callback);
    }
  }

  onMachineEventStarted(callback: (data: any) => void): void {
    if (this.socket) {
      this.socket.on('machineEventStarted', callback);
    }
  }

  onMachineEventEnded(callback: (data: any) => void): void {
    if (this.socket) {
      this.socket.on('machineEventEnded', callback);
    }
  }

  onWorkerEventStarted(callback: (data: any) => void): void {
    if (this.socket) {
      this.socket.on('workerEventStarted', callback);
    }
  }

  onWorkerEventEnded(callback: (data: any) => void): void {
    if (this.socket) {
      this.socket.on('workerEventEnded', callback);
    }
  }

  onDashboardUpdate(callback: (data: any) => void): void {
    if (this.socket) {
      this.socket.on('dashboardUpdate', callback);
    }
  }

  // Remove specific event listeners
  offWorkSessionStarted(callback: (data: any) => void): void {
    if (this.socket) {
      this.socket.off('workSessionStarted', callback);
    }
  }

  offWorkSessionEnded(callback: (data: any) => void): void {
    if (this.socket) {
      this.socket.off('workSessionEnded', callback);
    }
  }

  offMachineEventStarted(callback: (data: any) => void): void {
    if (this.socket) {
      this.socket.off('machineEventStarted', callback);
    }
  }

  offMachineEventEnded(callback: (data: any) => void): void {
    if (this.socket) {
      this.socket.off('machineEventEnded', callback);
    }
  }

  offWorkerEventStarted(callback: (data: any) => void): void {
    if (this.socket) {
      this.socket.off('workerEventStarted', callback);
    }
  }

  offWorkerEventEnded(callback: (data: any) => void): void {
    if (this.socket) {
      this.socket.off('workerEventEnded', callback);
    }
  }

  offDashboardUpdate(callback: (data: any) => void): void {
    if (this.socket) {
      this.socket.off('dashboardUpdate', callback);
    }
  }

  // Check connection status
  isConnected(): boolean {
    return this.socket?.connected || false;
  }

  getSocketId(): string | undefined {
    return this.socket?.id;
  }
}

export const socketService = new SocketService();
export default socketService;
