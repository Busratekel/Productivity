import axios from 'axios';
import { API_BASE_URL } from '../config/apiBase';



const api = axios.create({
  baseURL: API_BASE_URL,
  timeout: 10000,
  headers: {
    'Content-Type': 'application/json',
  },
});

// Dashboard API
export const dashboardApi = {
  getOverview: () => api.get('/dashboard/overview'),
  getShiftStatus: () => api.get('/dashboard/shift-status'),
  getMachineStatus: () => api.get('/dashboard/machine-status'),
};

// Shifts API
export const shiftsApi = {
  getAll: () => api.get('/shifts'),
  getById: (id: number) => api.get(`/shifts/${id}`),
  create: (data: CreateShiftRequest) => api.post('/shifts', data),
  update: (id: number, data: UpdateShiftRequest) => api.put(`/shifts/${id}`, data),
  delete: (id: number) => api.delete(`/shifts/${id}`),
};

// Employees API
export const employeesApi = {
  getAll: () => api.get('/employees'),
  getById: (id: number) => api.get(`/employees/${id}`),
  create: (data: CreateEmployeeRequest) => api.post('/employees', data),
  update: (id: number, data: UpdateEmployeeRequest) => api.put(`/employees/${id}`, data),
  delete: (id: number) => api.delete(`/employees/${id}`),
};

// Machines API
export const machinesApi = {
  getAll: () => api.get('/machines'),
  getById: (id: number) => api.get(`/machines/${id}`),
  create: (data: CreateMachineRequest) => api.post('/machines', data),
  update: (id: number, data: UpdateMachineRequest) => api.put(`/machines/${id}`, data),
  delete: (id: number) => api.delete(`/machines/${id}`),
  setProductionTarget: (id: number, data: SetProductionTargetRequest) => api.put(`/machines/${id}/production-target`, data),
};

// Work Sessions API
export const workSessionsApi = {
  startSession: (data: StartSessionRequest) => api.post('/work-sessions/start', data),
  endSession: (data: EndSessionRequest) => api.post('/work-sessions/end', data),
  updateProduction: (id: number, data: UpdateProductionRequest) => api.put(`/work-sessions/${id}/production`, data),
  getActiveSessions: () => api.get('/work-sessions/active'),
  getSessionHistory: (employeeId?: number, machineId?: number) => {
    const params = new URLSearchParams();
    if (employeeId) params.append('employeeId', employeeId.toString());
    if (machineId) params.append('machineId', machineId.toString());
    return api.get(`/work-sessions?${params.toString()}`);
  },
};

// Machine Events API
export const machineEventsApi = {
  startEvent: (data: StartMachineEventRequest) => api.post('/machine-events/start', data),
  endEvent: (id: number, data: EndMachineEventRequest) => api.put(`/machine-events/${id}/end`, data),
  getActiveEvents: () => api.get('/machine-events/active'),
};

// Worker Events API
export const workerEventsApi = {
  startEvent: (data: StartWorkerEventRequest) => api.post('/worker-events/start', data),
  endEvent: (id: number, data: EndWorkerEventRequest) => api.put(`/worker-events/${id}/end`, data),
  getActiveEvents: (employeeId?: number) => {
    const params = new URLSearchParams();
    if (employeeId) params.append('employeeId', employeeId.toString());
    return api.get(`/worker-events?${params.toString()}`);
  },
};

// PLC API
export const plcApi = {
  getConnectionStatus: () => api.get('/plc/status'),
  getAllMachinesStatus: () => api.get('/plc/machines'),
  getMachineStatus: (machineId: number) => api.get(`/plc/machines/${machineId}`),
  startMachine: (machineId: number) => api.post(`/plc/machines/${machineId}/start`),
  stopMachine: (machineId: number) => api.post(`/plc/machines/${machineId}/stop`),
  disconnect: () => api.post('/plc/disconnect'),
};

// Types
export interface CreateShiftRequest {
  name: string;
  startTime: string; // HH:mm format
  endTime: string; // HH:mm format
  description?: string;
}

export interface UpdateShiftRequest {
  name: string;
  startTime: string;
  endTime: string;
  description?: string;
}


export interface CreateEmployeeRequest {
  name: string;
  cardNumber: string;
  department: string;
  position: string;
  password?: string;
}

export interface UpdateEmployeeRequest {
  name: string;
  cardNumber: string;
  department: string;
  position: string;
  password?: string;
}

export interface CreateMachineRequest {
  name: string;
  model: string;
  description?: string;
  plcIpAddress: string;
  plcRack: number;
  plcSlot: number;
  scheduleStartDate?: string;
  scheduleEndDate?: string;
  isPlannedToWork?: boolean;
}

export interface UpdateMachineRequest {
  name: string;
  model: string;
  description?: string;
  plcIpAddress: string;
  plcRack: number;
  plcSlot: number;
  scheduleStartDate?: string;
  scheduleEndDate?: string;
  isPlannedToWork?: boolean;
}

export interface StartSessionRequest {
  employeeId: number;
  machineId: number;
}

export interface EndSessionRequest {
  employeeId: number;
  reason: string;
  productionCount?: number;
}

export interface UpdateProductionRequest {
  productionCount: number;
}

export interface SetProductionTargetRequest {
  dailyTarget?: number;
  hourlyTarget?: number;
}

export interface StartMachineEventRequest {
  machineId: number;
  eventType: 'TopluMola' | 'MakineArızasi' | 'Ihtiyac' | 'Diger';
  description?: string;
}

export interface EndMachineEventRequest {
  endTime: string; // ISO string
  description?: string;
}

export interface StartWorkerEventRequest {
  employeeId: number;
  eventType: 'KisiselMola' | 'VardiyaDegisimi' | 'Diger';
  description?: string;
}

export interface EndWorkerEventRequest {
  endTime: string; // ISO string
  description?: string;
}

// PLC Types
export interface MachineStatus {
  machineId: number;
  isRunning: boolean;
  isConnected: boolean;
  speed: number;
  productionCount: number;
  lastUpdated: string;
  error?: string;
}

export interface PLCConnectionStatus {
  isConnected: boolean;
}

export default api;
