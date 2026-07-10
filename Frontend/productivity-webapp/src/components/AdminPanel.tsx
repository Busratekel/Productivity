
import React, { useState, useEffect, useRef } from 'react';
import MachineStartWarnings from './MachineStartWarnings';
import MachineGroupAdminPanel from './MachineGroupAdminPanel';
import { useNavigate } from 'react-router-dom';
import AdminLogin from './AdminLogin';
import MachineSelectSettings from './MachineSelectSettings';
import { API_BASE_URL, apiUrl } from '../config/apiBase';



type MachineShiftFilterMetrics = {
  efficiency: number;
  operatingHours: number;
  workingHours: number;
  shiftHours: number;
  availableHours: number;
  breakdownHours: number;
  makineBaslatilmadiHours: number;
  excludedBreakHours: number;
  breakdownDetails: any[];
  netBreakdownDetails: any[];
  windowCount: number;
  shiftLabel: string;
};

function getShiftWindowElapsedHours(w: any, now: Date = new Date()): number {
  const startRaw = w.windowStart ?? w.WindowStart;
  const endRaw = w.windowEnd ?? w.WindowEnd;
  if (startRaw && endRaw) {
    const start = new Date(startRaw);
    const end = new Date(endRaw);
    if (!Number.isNaN(start.getTime()) && !Number.isNaN(end.getTime())) {
      const nowMs = now.getTime();
      if (nowMs <= start.getTime()) return 0;
      if (nowMs >= end.getTime()) {
        return (end.getTime() - start.getTime()) / 3_600_000;
      }
      return (nowMs - start.getTime()) / 3_600_000;
    }
  }
  return 0;
}

function isSingleDayLiveReport(reportStart: string, reportEnd: string): boolean {
  const todayKey = getLocalDateKey();
  return reportStart === todayKey && reportEnd === todayKey;
}

function isMultiDayReport(reportStart: string, reportEnd: string): boolean {
  return reportStart !== reportEnd;
}

function parseReportRangeBounds(reportStart: string, reportEnd: string): { start: Date; end: Date } {
  const start = new Date(reportStart.includes('T') ? reportStart : `${reportStart}T00:00:00`);
  const end = new Date(reportEnd.includes('T') ? reportEnd : `${reportEnd}T23:59:59.999`);
  return { start, end };
}

function windowOverlapsReportRange(w: any, reportStart: string, reportEnd: string): boolean {
  const ws = new Date(w.windowStart ?? w.WindowStart);
  const we = new Date(w.windowEnd ?? w.WindowEnd);
  if (Number.isNaN(ws.getTime()) || Number.isNaN(we.getTime())) return true;
  const { start, end } = parseReportRangeBounds(reportStart, reportEnd);
  return ws < end && we > start;
}

function getWindowHoursForMetrics(w: any, now: Date, preferBackendShiftHours: boolean): number {
  if (preferBackendShiftHours) {
    const shiftHours = Number(w.shiftHours ?? w.ShiftHours ?? 0);
    if (shiftHours > 0) return shiftHours;
  }
  return getShiftWindowElapsedHours(w, now);
}

function normalizeShiftTimeString(time: string): string {
  if (!time) return '00:00:00';
  const parts = time.split(':');
  return `${(parts[0] ?? '00').padStart(2, '0')}:${(parts[1] ?? '00').padStart(2, '0')}:${(parts[2] ?? '00').padStart(2, '0')}`;
}

function getShiftWindowOnDay(anchorDay: Date, startTime: string, endTime: string): { start: Date; end: Date } {
  const [sh, sm, ss] = normalizeShiftTimeString(startTime).split(':').map(Number);
  const [eh, em, es] = normalizeShiftTimeString(endTime).split(':').map(Number);
  const start = new Date(anchorDay);
  start.setHours(sh, sm, ss || 0, 0);
  const end = new Date(anchorDay);
  end.setHours(eh, em, es || 0, 0);
  if (end <= start) {
    end.setDate(end.getDate() + 1);
  }
  return { start, end };
}

function isOvernightMorningShift(shift: ShiftFE): boolean {
  const [sh] = normalizeShiftTimeString(shift.startTime).split(':').map(Number);
  const [eh] = normalizeShiftTimeString(shift.endTime).split(':').map(Number);
  return sh < 8 && (eh <= sh || eh <= 8);
}

function enumerateShiftWindowsNearNow(shift: ShiftFE, now: Date): { start: Date; end: Date }[] {
  const windows: { start: Date; end: Date }[] = [];
  for (let dayOffset = -1; dayOffset <= 2; dayOffset += 1) {
    const day = new Date(now);
    day.setHours(0, 0, 0, 0);
    day.setDate(day.getDate() + dayOffset);
    windows.push(getShiftWindowOnDay(day, shift.startTime, shift.endTime));
  }
  return windows;
}

function getLocalDateKey(date: Date = new Date()): string {
  const y = date.getFullYear();
  const m = String(date.getMonth() + 1).padStart(2, '0');
  const d = String(date.getDate()).padStart(2, '0');
  return `${y}-${m}-${d}`;
}

function buildShiftCatalogForMetrics(
  machines: any[],
  selectedShiftIds: number[],
  shiftsCatalog: ShiftFE[]
): ShiftFE[] {
  if (shiftsCatalog.length) return shiftsCatalog;

  const map = new Map<number, ShiftFE>();
  machines.flatMap((m) => m.shiftBreakdown || m.ShiftBreakdown || []).forEach((w: any) => {
    const id = Number(w.shiftId ?? w.ShiftId);
    if (Number.isNaN(id) || !selectedShiftIds.includes(id) || map.has(id)) return;

    const ws = new Date(w.windowStart ?? w.WindowStart);
    const we = new Date(w.windowEnd ?? w.WindowEnd);
    if (Number.isNaN(ws.getTime()) || Number.isNaN(we.getTime())) return;

    map.set(id, {
      id,
      name: w.shiftName ?? w.ShiftName ?? `Vardiya ${id}`,
      startTime: `${String(ws.getHours()).padStart(2, '0')}:${String(ws.getMinutes()).padStart(2, '0')}:00`,
      endTime: `${String(we.getHours()).padStart(2, '0')}:${String(we.getMinutes()).padStart(2, '0')}:00`,
      isActive: true,
      isDefault: false,
    });
  });

  return Array.from(map.values());
}

function augmentLiveShiftWindows(
  windows: any[],
  selectedShiftIds: number[],
  shiftsCatalog: ShiftFE[],
  now: Date
): any[] {
  const augmented = [...windows];
  selectedShiftIds.forEach((shiftId) => {
    const shift = shiftsCatalog.find((s) => s.id === shiftId);
    if (!shift) return;

    enumerateShiftWindowsNearNow(shift, now).forEach((window) => {
      const exists = augmented.some((w) => {
        const wShiftId = Number(w.shiftId ?? w.ShiftId);
        if (wShiftId !== shiftId) return false;
        const ws = new Date(w.windowStart ?? w.WindowStart);
        return !Number.isNaN(ws.getTime()) && Math.abs(ws.getTime() - window.start.getTime()) < 60_000;
      });
      if (exists) return;

      const isFuture = window.start > now;
      augmented.push({
        shiftId,
        shiftName: shift.name,
        windowStart: window.start.toISOString(),
        windowEnd: window.end.toISOString(),
        shiftHours: (window.end.getTime() - window.start.getTime()) / 3_600_000,
        operatingHours: isFuture ? 0 : undefined,
        OperatingHours: isFuture ? 0 : undefined,
        effectiveHours: isFuture ? 0 : undefined,
        EffectiveHours: isFuture ? 0 : undefined,
        breakdownHours: 0,
        makineBaslatilmadiHours: 0,
        excludedBreakHours: 0,
        breakdownDetails: [],
      });
    });
  });
  return augmented;
}

function zeroOutFutureShiftWindow(w: any, now: Date): any {
  const start = new Date(w.windowStart ?? w.WindowStart);
  if (Number.isNaN(start.getTime()) || start <= now) return w;
  return {
    ...w,
    operatingHours: 0,
    OperatingHours: 0,
    effectiveHours: 0,
    EffectiveHours: 0,
    breakdownHours: 0,
    BreakdownHours: 0,
    makineBaslatilmadiHours: 0,
    MakineBaslatilmadiHours: 0,
    excludedBreakHours: 0,
    ExcludedBreakHours: 0,
    breakdownDetails: [],
    BreakdownDetails: [],
  };
}

function selectLiveShiftWindows(
  windows: any[],
  selectedShiftIds: number[],
  shiftsCatalog: ShiftFE[],
  now: Date = new Date()
): any[] {
  const byShift = new Map<number, any[]>();
  windows.forEach((w) => {
    const shiftId = Number(w.shiftId ?? w.ShiftId);
    if (Number.isNaN(shiftId)) return;
    if (!byShift.has(shiftId)) byShift.set(shiftId, []);
    byShift.get(shiftId)!.push(w);
  });

  const picked: any[] = [];
  selectedShiftIds.forEach((shiftId) => {
    const list = byShift.get(shiftId) || [];
    const shiftMeta = shiftsCatalog.find((s) => s.id === shiftId);
    const parsed = list
      .map((w) => ({
        w,
        start: new Date(w.windowStart ?? w.WindowStart),
        end: new Date(w.windowEnd ?? w.WindowEnd),
      }))
      .filter((p) => !Number.isNaN(p.start.getTime()) && !Number.isNaN(p.end.getTime()));

    const current = parsed.find((p) => now >= p.start && now < p.end);
    if (current) {
      picked.push(current.w);
      return;
    }

    const past = parsed
      .filter((p) => p.end <= now)
      .sort((a, b) => b.end.getTime() - a.end.getTime())[0];
    const upcoming = parsed
      .filter((p) => p.start > now)
      .sort((a, b) => a.start.getTime() - b.start.getTime())[0];

    if (shiftMeta && isOvernightMorningShift(shiftMeta) && past && upcoming) {
      picked.push(now.getHours() >= 16 ? upcoming.w : past.w);
      return;
    }
    if (past) {
      picked.push(past.w);
      return;
    }
    if (upcoming) {
      picked.push(upcoming.w);
    }
  });

  return picked.map((w) => zeroOutFutureShiftWindow(w, now));
}

function getMachineShiftFilterMetrics(
  machines: any[],
  selectedShiftIds: number[],
  isLiveRange = false,
  shiftsCatalog: ShiftFE[] = [],
  reportStart = '',
  reportEnd = ''
): MachineShiftFilterMetrics | null {
  if (!machines.length) return null;

  const multiDay = reportStart && reportEnd && isMultiDayReport(reportStart, reportEnd);
  const singleDayLive = reportStart && reportEnd
    ? isSingleDayLiveReport(reportStart, reportEnd)
    : isLiveRange;
  const preferBackendShiftHours = multiDay || !singleDayLive;

  let windows = machines.flatMap((m) => {
    const rows = m.shiftBreakdown || m.ShiftBreakdown || [];
    if (!selectedShiftIds.length) return rows;
    return rows.filter((w: any) => selectedShiftIds.includes(Number(w.shiftId ?? w.ShiftId)));
  });

  const now = new Date();
  if (reportStart && reportEnd) {
    windows = windows.filter((w) => windowOverlapsReportRange(w, reportStart, reportEnd));
    windows = windows.filter((w) => {
      const start = new Date(w.windowStart ?? w.WindowStart);
      return Number.isNaN(start.getTime()) || start <= now;
    });
  }

  if (singleDayLive && selectedShiftIds.length > 0) {
    const catalog = buildShiftCatalogForMetrics(machines, selectedShiftIds, shiftsCatalog);
    windows = augmentLiveShiftWindows(windows, selectedShiftIds, catalog, now);
    windows = selectLiveShiftWindows(windows, selectedShiftIds, catalog, now);
  }

  if (!windows.length) return null;
  const operatingHoursSum = windows.reduce((acc: number, w: any) => acc + Number(w.operatingHours ?? w.OperatingHours ?? 0), 0);
  const workingHoursSum = windows.reduce((acc: number, w: any) => acc + Number(w.effectiveHours ?? w.EffectiveHours ?? 0), 0);
  const elapsedHoursSum = windows.reduce(
    (acc: number, w: any) => acc + getWindowHoursForMetrics(w, now, preferBackendShiftHours),
    0
  );
  const breakdownHoursSum = windows.reduce((acc: number, w: any) => acc + Number(w.breakdownHours ?? w.BreakdownHours ?? 0), 0);
  const makineBaslatilmadiSum = windows.reduce((acc: number, w: any) => acc + Number(w.makineBaslatilmadiHours ?? w.MakineBaslatilmadiHours ?? 0), 0);
  const excludedBreakSum = windows.reduce((acc: number, w: any) => acc + Number(w.excludedBreakHours ?? w.ExcludedBreakHours ?? 0), 0);
  const availableHoursSum = windows.reduce((acc: number, w: any) => acc + Number(w.availableHours ?? w.AvailableHours ?? 0), 0);
  const breakdownDetails = windows.flatMap((w: any) => w.breakdownDetails || w.BreakdownDetails || []);
  const netBreakdownDetails = windows.flatMap((w: any) => w.netBreakdownDetails || w.NetBreakdownDetails || []);
  const shiftNames = [...new Set(windows.map((w: any) => w.shiftName || w.ShiftName).filter(Boolean))];

  const perMachineDivisor = machines.length > 1 ? machines.length : 1;
  const workingForEfficiency = operatingHoursSum;
  const availableForEfficiency = windows.reduce((acc: number, w: any) => {
    const elapsed = getWindowHoursForMetrics(w, now, preferBackendShiftHours);
    const excluded = Number(w.excludedBreakHours ?? w.ExcludedBreakHours ?? 0);
    const backendAvailable = Number(w.availableHours ?? w.AvailableHours ?? 0);
    if (backendAvailable > 0 && preferBackendShiftHours) {
      return acc + backendAvailable;
    }
    return acc + Math.max(0, elapsed - excluded);
  }, 0);
  const efficiency = availableForEfficiency > 0 && workingForEfficiency > 0
    ? (workingForEfficiency / availableForEfficiency) * 100
    : 0;

  return {
    efficiency,
    operatingHours: operatingHoursSum / perMachineDivisor,
    workingHours: workingHoursSum / perMachineDivisor,
    shiftHours: elapsedHoursSum / perMachineDivisor,
    availableHours: availableHoursSum / perMachineDivisor,
    breakdownHours: breakdownHoursSum / perMachineDivisor,
    makineBaslatilmadiHours: makineBaslatilmadiSum / perMachineDivisor,
    excludedBreakHours: excludedBreakSum / perMachineDivisor,
    breakdownDetails,
    netBreakdownDetails,
    windowCount: windows.length,
    shiftLabel: selectedShiftIds.length
      ? shiftNames.join(' + ')
      : 'Tüm vardiyalar (toplam)',
  };
}

function collectAvailableShiftSummaries(machines: any[]) {
  const map = new Map<number, { shiftId: number; shiftName: string; avgEfficiencyPercent: number; windowCount: number }>();
  machines.forEach((m) => {
    (m.shiftSummaries || m.ShiftSummaries || []).forEach((s: any) => {
      const id = Number(s.shiftId ?? s.ShiftId);
      if (Number.isNaN(id)) return;
      map.set(id, {
        shiftId: id,
        shiftName: s.shiftName ?? s.ShiftName ?? `Vardiya ${id}`,
        avgEfficiencyPercent: Number(s.avgEfficiencyPercent ?? s.AvgEfficiencyPercent ?? 0),
        windowCount: Number(s.windowCount ?? s.WindowCount ?? 0),
      });
    });
  });
  return Array.from(map.values()).sort((a, b) => a.shiftName.localeCompare(b.shiftName));
}

function mergeMachineShiftOptions(
  reportSummaries: ReturnType<typeof collectAvailableShiftSummaries>,
  assignedShifts: ShiftSummaryOption[]
): ShiftSummaryOption[] {
  const map = new Map<number, ShiftSummaryOption>();
  assignedShifts.forEach((s) => {
    map.set(s.shiftId, { ...s, avgEfficiencyPercent: 0 });
  });
  reportSummaries.forEach((s) => {
    const existing = map.get(s.shiftId);
    map.set(s.shiftId, existing
      ? { ...existing, ...s, shiftName: s.shiftName || existing.shiftName }
      : s);
  });
  return Array.from(map.values()).sort((a, b) => a.shiftName.localeCompare(b.shiftName));
}

function enrichShiftOptionsWithChartMetrics(
  options: ShiftSummaryOption[],
  machine: any,
  isLiveRange: boolean,
  shiftsCatalog: ShiftFE[],
  reportStart = '',
  reportEnd = ''
): ShiftSummaryOption[] {
  return options.map((shift) => {
    const metrics = getMachineShiftFilterMetrics(
      [machine],
      [shift.shiftId],
      isLiveRange,
      shiftsCatalog,
      reportStart,
      reportEnd
    );
    if (!metrics) return shift;
    return { ...shift, avgEfficiencyPercent: metrics.efficiency };
  });
}

function collectAssignedShiftsFromMachine(machine: any): ShiftSummaryOption[] {
  const map = new Map<number, ShiftSummaryOption>();

  (machine?.shiftSummaries || machine?.ShiftSummaries || []).forEach((s: any) => {
    const id = Number(s.shiftId ?? s.ShiftId);
    if (Number.isNaN(id)) return;
    map.set(id, {
      shiftId: id,
      shiftName: s.shiftName ?? s.ShiftName ?? `Vardiya ${id}`,
      avgEfficiencyPercent: Number(s.avgEfficiencyPercent ?? s.AvgEfficiencyPercent ?? 0),
    });
  });

  (machine?.shiftBreakdown || machine?.ShiftBreakdown || []).forEach((w: any) => {
    const id = Number(w.shiftId ?? w.ShiftId);
    if (Number.isNaN(id) || map.has(id)) return;
    map.set(id, {
      shiftId: id,
      shiftName: w.shiftName ?? w.ShiftName ?? `Vardiya ${id}`,
      avgEfficiencyPercent: 0,
    });
  });

  return Array.from(map.values()).sort((a, b) => a.shiftName.localeCompare(b.shiftName));
}

function resolveDefaultShiftFromCatalog(shiftsCatalog: ShiftFE[]): ShiftSummaryOption | null {
  const defaultShift = shiftsCatalog.find((s) => s.isDefault && s.isActive);
  if (!defaultShift) return null;
  return {
    shiftId: defaultShift.id,
    shiftName: defaultShift.name,
    avgEfficiencyPercent: 0,
  };
}

function resolveEffectiveAssignedShifts(
  machine: any,
  assignedShifts: ShiftSummaryOption[],
  shiftsCatalog: ShiftFE[] = []
): ShiftSummaryOption[] {
  if (assignedShifts.length) return assignedShifts;
  const fromReport = collectAssignedShiftsFromMachine(machine);
  if (fromReport.length) return fromReport;
  // Atama yoksa varsayılan vardiya
  const defaultShift = resolveDefaultShiftFromCatalog(shiftsCatalog);
  return defaultShift ? [defaultShift] : [];
}

function resolveDefaultMachineChartShiftIds(
  machine: any,
  assignedShifts: ShiftSummaryOption[],
  isLiveRange: boolean,
  shiftsCatalog: ShiftFE[] = [],
): number[] {
  const effectiveShifts = resolveEffectiveAssignedShifts(machine, assignedShifts, shiftsCatalog);
  const assignedIds = effectiveShifts.map((s) => s.shiftId);
  if (!assignedIds.length) return [];

  if (!isLiveRange) {
    return assignedIds;
  }

  // Tek atanmış vardiya: bitmiş olsa bile bugünkü o vardiya penceresi
  if (assignedIds.length === 1) {
    return assignedIds;
  }

  const now = new Date();
  const currentFromBreakdown: number[] = Array.from(new Set(
    (machine?.shiftBreakdown || machine?.ShiftBreakdown || [])
      .filter((w: any) => {
        const ws = new Date(w.windowStart ?? w.WindowStart);
        const we = new Date(w.windowEnd ?? w.WindowEnd);
        return !Number.isNaN(ws.getTime()) && !Number.isNaN(we.getTime()) && now >= ws && now < we;
      })
      .map((w: any) => Number(w.shiftId ?? w.ShiftId))
      .filter((id: number) => !Number.isNaN(id) && assignedIds.includes(id))
  ));
  if (currentFromBreakdown.length) return currentFromBreakdown;

  const currentName = (machine?.currentShiftName ?? machine?.CurrentShiftName ?? '').toString().trim();
  if (currentName) {
    const activeIds = effectiveShifts
      .filter((s) => s.shiftName === currentName)
      .map((s) => s.shiftId);
    if (activeIds.length) return activeIds;
  }

  return [];
}

function scaleBreakdownHoursMap(
  hoursByReason: Record<string, number>,
  capHours: number
): Record<string, number> {
  const entries = Object.entries(hoursByReason);
  const total = entries.reduce((acc, [, hours]) => acc + hours, 0);
  if (total <= capHours || total <= 0 || capHours <= 0) {
    return hoursByReason;
  }
  const scale = capHours / total;
  return Object.fromEntries(entries.map(([reason, hours]) => [reason, hours * scale]));
}

type CalloutSide = 'right' | 'left' | 'top' | 'bottom';

type MachineChartCalloutSpec = {
  startAngle: number;
  endAngle: number;
  color: string;
  label: string;
  shortLabel: string;
  value: number;
  valueText: string;
  percent: string;
  arcPoint: { x: number; y: number };
  midAngle: number;
  side: CalloutSide;
  spineX: number;
  spineY: number;
  labelX: number;
  labelY: number;
  boxWidth: number;
  boxHeight: number;
};

const CALLOUT_CHAR_WIDTH = 6.5;
const CALLOUT_BOX_PADDING_X = 18;
const CALLOUT_BOX_HEIGHT = 36;
const CALLOUT_BOX_GAP = 8;
const CALLOUT_SPINE_LANE = 10;

function estimateMachineChartCalloutBox(label: string, valueMinutes: number) {
  const valueText = `${Math.max(0, Math.round(Number(valueMinutes || 0)))} dk`;
  const shortLabel = label.length > 26 ? `${label.slice(0, 24)}…` : label;
  const boxWidth = Math.max(shortLabel.length, valueText.length) * CALLOUT_CHAR_WIDTH + CALLOUT_BOX_PADDING_X;
  return { shortLabel, valueText, boxWidth, boxHeight: CALLOUT_BOX_HEIGHT };
}

function getCalloutBounds(spec: MachineChartCalloutSpec) {
  const boxX = spec.labelX - spec.boxWidth / 2;
  const boxY = spec.labelY - spec.boxHeight / 2;
  return {
    left: boxX,
    right: boxX + spec.boxWidth,
    top: boxY,
    bottom: boxY + spec.boxHeight,
  };
}

function getCalloutQuadrant(midAngle: number): CalloutSide {
  const angle = ((midAngle % 360) + 360) % 360;
  if (angle >= 45 && angle < 135) return 'right';
  if (angle >= 135 && angle < 225) return 'bottom';
  if (angle >= 225 && angle < 315) return 'left';
  return 'top';
}

function rebalanceCalloutSides(specs: MachineChartCalloutSpec[], maxPerSide = 5) {
  const groups: Record<CalloutSide, MachineChartCalloutSpec[]> = {
    right: [],
    left: [],
    top: [],
    bottom: [],
  };
  specs.forEach((spec) => groups[spec.side].push(spec));

  const fallbacks: Record<CalloutSide, CalloutSide[]> = {
    left: ['top', 'bottom', 'right'],
    right: ['bottom', 'top', 'left'],
    top: ['left', 'right', 'bottom'],
    bottom: ['right', 'left', 'top'],
  };

  (['left', 'right', 'top', 'bottom'] as CalloutSide[]).forEach((side) => {
    while (groups[side].length > maxPerSide) {
      const moving = [...groups[side]].sort((a, b) => {
        if (a.value !== b.value) return a.value - b.value;
        return a.midAngle - b.midAngle;
      })[0];
      groups[side] = groups[side].filter((spec) => spec !== moving);
      const target = fallbacks[side].find((candidate) => groups[candidate].length < maxPerSide) || fallbacks[side][0];
      moving.side = target;
      groups[target].push(moving);
    }
  });
}

type CalloutPadding = {
  left: number;
  right: number;
  top: number;
  bottom: number;
};

function estimateRequiredCalloutPadding(
  specs: MachineChartCalloutSpec[],
  radius: number,
  stroke: number,
  chartDiameter: number
): CalloutPadding {
  const groups: Record<CalloutSide, MachineChartCalloutSpec[]> = {
    right: [],
    left: [],
    top: [],
    bottom: [],
  };
  specs.forEach((spec) => groups[spec.side].push(spec));

  const CONNECTOR = 12;
  const LABEL_GAP = 8;
  const MARGIN = 10;
  const MIN_PAD = 48;
  const MAX_PAD = 250;
  const ringOuter = radius + stroke / 2;
  const half = chartDiameter / 2;

  const horizontalPad = (group: MachineChartCalloutSpec[]) => {
    if (!group.length) return MIN_PAD;
    const maxBoxWidth = Math.max(...group.map((spec) => spec.boxWidth), 80);
    const laneSpan = Math.max(0, group.length - 1) * CALLOUT_SPINE_LANE;
    const need = ringOuter + CONNECTOR + LABEL_GAP + laneSpan + maxBoxWidth + MARGIN - half;
    return Math.min(MAX_PAD, Math.max(MIN_PAD, Math.ceil(need)));
  };

  const verticalPad = (group: MachineChartCalloutSpec[]) => {
    if (!group.length) return MIN_PAD;
    const maxBoxHeight = Math.max(...group.map((spec) => spec.boxHeight), CALLOUT_BOX_HEIGHT);
    const laneSpan = Math.max(0, group.length - 1) * CALLOUT_SPINE_LANE;
    const need = ringOuter + CONNECTOR + LABEL_GAP + laneSpan + maxBoxHeight + MARGIN - half;
    return Math.min(MAX_PAD, Math.max(MIN_PAD, Math.ceil(need)));
  };

  return {
    left: horizontalPad(groups.left),
    right: horizontalPad(groups.right),
    top: verticalPad(groups.top),
    bottom: verticalPad(groups.bottom),
  };
}

function layoutVerticalCallouts(
  group: MachineChartCalloutSpec[],
  side: 'left' | 'right',
  chartCx: number,
  chartCy: number,
  radius: number,
  stroke: number
) {
  if (!group.length) return;

  const CONNECTOR = 12;
  const LABEL_GAP = 8;
  const ringOuter = radius + stroke / 2;
  const laneSpan = Math.max(0, group.length - 1) * CALLOUT_SPINE_LANE;
  const pieEdgeX = side === 'right' ? chartCx + ringOuter : chartCx - ringOuter;
  const baseSpineX = side === 'right'
    ? pieEdgeX + CONNECTOR
    : pieEdgeX - CONNECTOR;
  const columnEdgeX = side === 'right'
    ? baseSpineX + LABEL_GAP + laneSpan
    : baseSpineX - LABEL_GAP - laneSpan;

  group.sort((a, b) => a.arcPoint.y - b.arcPoint.y);

  const step = CALLOUT_BOX_HEIGHT + CALLOUT_BOX_GAP;
  const totalHeight = group.length * step - CALLOUT_BOX_GAP;
  let cursorY = chartCy - totalHeight / 2 + CALLOUT_BOX_HEIGHT / 2;

  group.forEach((spec, index) => {
    spec.side = side;
    spec.spineX = side === 'right'
      ? baseSpineX + index * CALLOUT_SPINE_LANE
      : baseSpineX - index * CALLOUT_SPINE_LANE;
    spec.spineY = cursorY;
    spec.labelY = cursorY;
    spec.labelX = side === 'right'
      ? columnEdgeX + spec.boxWidth / 2
      : columnEdgeX - spec.boxWidth / 2;
    cursorY += step;
  });
}

function layoutHorizontalCallouts(
  group: MachineChartCalloutSpec[],
  side: 'top' | 'bottom',
  chartCx: number,
  chartCy: number,
  radius: number,
  stroke: number
) {
  if (!group.length) return;

  const CONNECTOR = 12;
  const LABEL_GAP = 8;
  const ringOuter = radius + stroke / 2;
  const pieEdgeY = side === 'top' ? chartCy - ringOuter : chartCy + ringOuter;
  const spineY = side === 'top' ? pieEdgeY - CONNECTOR : pieEdgeY + CONNECTOR;
  const laneSpan = Math.max(0, group.length - 1) * CALLOUT_SPINE_LANE;
  const rowEdgeY = side === 'top'
    ? spineY - LABEL_GAP - laneSpan
    : spineY + LABEL_GAP + laneSpan;

  group.sort((a, b) => a.arcPoint.x - b.arcPoint.x);

  const totalWidth = group.reduce((sum, spec) => sum + spec.boxWidth, 0)
    + Math.max(0, group.length - 1) * CALLOUT_BOX_GAP;
  let cursorX = chartCx - totalWidth / 2;

  group.forEach((spec, index) => {
    spec.side = side;
    spec.spineY = side === 'top'
      ? spineY - index * CALLOUT_SPINE_LANE
      : spineY + index * CALLOUT_SPINE_LANE;
    spec.labelX = cursorX + spec.boxWidth / 2;
    spec.labelY = side === 'top'
      ? rowEdgeY - spec.boxHeight / 2
      : rowEdgeY + spec.boxHeight / 2;
    spec.spineX = spec.labelX;
    cursorX += spec.boxWidth + CALLOUT_BOX_GAP;
  });
}

function polarToCartesian(cx: number, cy: number, r: number, angle: number) {
  const rad = (angle - 90) * Math.PI / 180.0;
  return { x: cx + (r * Math.cos(rad)), y: cy + (r * Math.sin(rad)) };
}

function buildMachineChartCallouts(
  arcs: { start: number; end: number; color: string; label: string; value: number }[],
  chartCx: number,
  chartCy: number,
  radius: number,
  stroke: number,
  totalPieMin: number
): MachineChartCalloutSpec[] {
  const MIN_SLICE_ANGLE = 1.5;

  const specs = arcs
    .filter((arc) => arc.end > arc.start && arc.value > 0 && (arc.end - arc.start) >= MIN_SLICE_ANGLE)
    .map((arc) => {
      const sliceAngle = arc.end - arc.start;
      const midAngle = arc.start + sliceAngle / 2;
      const percent = totalPieMin > 0 ? ((arc.value / totalPieMin) * 100).toFixed(1) : '0.0';
      const arcPoint = polarToCartesian(chartCx, chartCy, radius, midAngle);
      const box = estimateMachineChartCalloutBox(arc.label, arc.value);

      return {
        startAngle: arc.start,
        endAngle: arc.end,
        color: arc.color,
        label: arc.label,
        shortLabel: box.shortLabel,
        value: arc.value,
        valueText: box.valueText,
        percent,
        arcPoint,
        midAngle,
        side: getCalloutQuadrant(midAngle),
        spineX: 0,
        spineY: 0,
        labelX: 0,
        labelY: 0,
        boxWidth: box.boxWidth,
        boxHeight: box.boxHeight,
      };
    });

  rebalanceCalloutSides(specs, 4);

  layoutVerticalCallouts(specs.filter((spec) => spec.side === 'right'), 'right', chartCx, chartCy, radius, stroke);
  layoutVerticalCallouts(specs.filter((spec) => spec.side === 'left'), 'left', chartCx, chartCy, radius, stroke);
  layoutHorizontalCallouts(specs.filter((spec) => spec.side === 'top'), 'top', chartCx, chartCy, radius, stroke);
  layoutHorizontalCallouts(specs.filter((spec) => spec.side === 'bottom'), 'bottom', chartCx, chartCy, radius, stroke);

  return specs;
}

function getMachineChartMetrics(
  machines: any[],
  selectedShiftIds: number[],
  assignedShifts: ShiftSummaryOption[],
  isLiveRange: boolean,
  shiftsCatalog: ShiftFE[],
  reportStart = '',
  reportEnd = ''
): MachineShiftFilterMetrics | null {
  if (!machines.length) return null;

  if (selectedShiftIds.length > 0) {
    return getMachineShiftFilterMetrics(
      machines,
      selectedShiftIds,
      isLiveRange,
      shiftsCatalog,
      reportStart,
      reportEnd
    );
  }

  if (machines.length !== 1) return null;

  const machine = machines[0];
  const effectiveShifts = resolveEffectiveAssignedShifts(machine, assignedShifts, shiftsCatalog);
  const singleDayLive = reportStart && reportEnd
    ? isSingleDayLiveReport(reportStart, reportEnd)
    : isLiveRange;
  const defaultIds = resolveDefaultMachineChartShiftIds(machine, assignedShifts, singleDayLive, shiftsCatalog);
  if (!defaultIds.length) return null;

  const metrics = getMachineShiftFilterMetrics(
    machines,
    defaultIds,
    isLiveRange,
    shiftsCatalog,
    reportStart,
    reportEnd
  );
  if (!metrics) return null;

  const usingSingleAssignedShift = effectiveShifts.length === 1 && defaultIds.length === 1;
  const matchedShift = effectiveShifts.find((s) => s.shiftId === defaultIds[0]);
  return {
    ...metrics,
    shiftLabel: isLiveRange
      ? (metrics.shiftLabel || matchedShift?.shiftName || 'Günlük vardiya')
      : usingSingleAssignedShift
        ? (matchedShift?.shiftName || metrics.shiftLabel)
        : metrics.shiftLabel,
  };
}

type ShiftSummaryOption = {
  shiftId: number;
  shiftName: string;
  avgEfficiencyPercent: number;
};

function ShiftMultiSelectDropdown({
  shifts,
  selectedIds,
  onChange,
}: {
  shifts: ShiftSummaryOption[];
  selectedIds: number[];
  onChange: (ids: number[]) => void;
}) {
  const [open, setOpen] = useState(false);
  const rootRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    const onDocClick = (e: MouseEvent) => {
      if (rootRef.current && !rootRef.current.contains(e.target as Node)) {
        setOpen(false);
      }
    };
    document.addEventListener('mousedown', onDocClick);
    return () => document.removeEventListener('mousedown', onDocClick);
  }, []);

  const selectedLabels = shifts
    .filter((s) => selectedIds.includes(s.shiftId))
    .map((s) => s.shiftName);

  const buttonLabel = selectedIds.length === 0
    ? 'Tüm vardiyalar (toplam)'
    : selectedLabels.length <= 2
      ? selectedLabels.join(', ')
      : `${selectedIds.length} vardiya seçili`;

  return (
    <div ref={rootRef} style={{ position: 'relative', minWidth: 200, maxWidth: 260 }}>
      <button
        type="button"
        className="form-select"
        onClick={() => setOpen((prev) => !prev)}
        style={{
          width: '100%',
          textAlign: 'left',
          cursor: 'pointer',
          display: 'flex',
          alignItems: 'center',
          justifyContent: 'space-between',
          gap: '8px',
        }}
      >
        <span style={{ overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>
          {buttonLabel}
        </span>
        <span aria-hidden style={{ flexShrink: 0, opacity: 0.85 }}>▾</span>
      </button>
      {open && (
        <div
          style={{
            position: 'absolute',
            top: 'calc(100% + 4px)',
            left: 0,
            right: 0,
            zIndex: 100,
            background: '#4b5563',
            border: '1px solid #374151',
            borderRadius: 10,
            boxShadow: '0 8px 24px rgba(0,0,0,0.18)',
            padding: '4px 0',
            maxHeight: 280,
            overflowY: 'auto',
          }}
        >
          <label
            style={{
              display: 'flex',
              alignItems: 'center',
              gap: '10px',
              padding: '10px 14px',
              cursor: 'pointer',
              fontSize: '0.95rem',
              color: '#f9fafb',
            }}
            onMouseDown={(e) => e.preventDefault()}
          >
            <input
              type="checkbox"
              checked={selectedIds.length === 0}
              onChange={() => onChange([])}
            />
            Tüm vardiyalar (toplam)
          </label>
          {shifts.map((shift) => (
            <label
              key={shift.shiftId}
              style={{
                display: 'flex',
                alignItems: 'center',
                gap: '10px',
                padding: '10px 14px',
                cursor: 'pointer',
                fontSize: '0.95rem',
                color: '#f9fafb',
              }}
              onMouseDown={(e) => e.preventDefault()}
            >
              <input
                type="checkbox"
                checked={selectedIds.includes(shift.shiftId)}
                onChange={(e) => {
                  if (e.target.checked) {
                    onChange(selectedIds.length === 0 ? [shift.shiftId] : [...selectedIds, shift.shiftId]);
                  } else {
                    onChange(selectedIds.filter((id) => id !== shift.shiftId));
                  }
                }}
              />
              <span style={{ flex: 1 }}>{shift.shiftName}</span>
              <span style={{ color: '#d1d5db', fontSize: '0.88rem' }}>
                %{shift.avgEfficiencyPercent.toFixed(1)}
              </span>
            </label>
          ))}
        </div>
      )}
    </div>
  );
}

interface Employee {
  id: number;
  name: string;
  cardNumber: string;
  department: string;
  position: string;
  currentMachine?: string;
  workStartTime?: string;
  workEndTime?: string;
  totalWorkTime?: string;
  sessionStartTime?: string; // ISO string formatında
  clockInTime?: string; // Sabah kart okutma zamanı
  isActive: boolean;
}

interface Machine {
  id: number;
  name: string;
  code: string;
  isRunning: boolean;
  isConnected?: boolean;
  assignedEmployee?: string;
  workStartTime?: string;
  status: string;
  speed?: number;
  productionCount?: number;
  // Hedef üretim alanları (backend: DailyTargetProduction/HourlyTargetProduction -> camelCase JSON)
  dailyTargetProduction?: number;
  hourlyTargetProduction?: number;
  scheduleStartDate?: string;
  scheduleEndDate?: string;
  isPlannedToWork?: boolean;
  GroupId?: number;
}

interface WorkSession {
  id: number;
  employeeId: number;
  employeeName: string;
  machineId: number;
  machineName: string;
  startTime: string;
  endTime?: string;
  duration: string;
  workType?: string;
  productName?: string;
  packagingType?: string;
  tailoringStationId?: number;
  packagingStationId?: number;
  productionCount?: number;
  productionOrder?: ProductionOrder;
}

interface ProductionOrder {
  id: number;
  orderCode: string;
  productName: string;
  machineId: number;
  machineName: string;
  plannedQuantity: number;
  plannedEmployeeCount: number;
  dailyTargetQuantity: number;
  actualQuantity: number;
  startDate: string;
  endDate: string;
  actualStartDate?: string;
  actualEndDate?: string;
  status: 'Planned' | 'InProgress' | 'Completed' | 'Cancelled';
  notes?: string;
  createdBy?: string;
  createdAt: string;
  updatedAt?: string;
  progress: number;
  workSessionCount?: number;
  currentEmployees?: number;
}

interface TailoringStation {
  id: number;
  name: string;
  productName?: string;
  plannedEmployeeCount: number;
  plannedQuantity: number;
  dailyTargetQuantity: number; // Günlük hedef
  currentEmployees?: number;
  currentQuantity?: number;
  status: string; // "Planned", "InProgress", "Completed"
  isActive: boolean;
  startDate: string;
  endDate: string; // Artık zorunlu
  utilizationPercent?: number;
  completionPercent?: number;
}

interface PackagingStation {
  id: number;
  name: string;
  productName: string;
  plannedEmployeeCount: number;
  plannedQuantity: number;
  currentEmployees?: number;
  currentQuantity?: number; // Gerçekleşen miktar
  packagedQuantity?: number;
  dailyTargetQuantity?: number; // Günlük hedef
  packagingDistribution?: Array<{type: string; count: number}>;
  availablePackagingTypes?: string;
  status: string; // "Planned", "InProgress", "Completed"
  isActive: boolean;
  startDate: string;
  endDate?: string;
  utilizationPercent?: number;
  completionPercent?: number;
}

// Vardiya arayüzü (frontend)
interface ShiftFE {
  id: number;
  name: string;
  startTime: string; // HH:mm:ss veya HH:mm
  endTime: string;   // HH:mm:ss veya HH:mm
  description?: string;
  isActive: boolean;
  isDefault: boolean;
  breaks?: ShiftBreakFE[]; // Vardiya molaları
  startDate?: string;
  endDate?: string;
}

interface ShiftBreakFE {
  id?: number;
  shiftId?: number;
  name: string;
  startTime: string; // HH:mm:ss
  endTime: string;   // HH:mm:ss
  durationHours?: number;
  isActive: boolean;
}

interface MachineBreakPolicyRow {
  shiftBreakId: number;
  shiftId: number;
  shiftName: string;
  breakName: string;
  startTime: string;
  endTime: string;
  includeInDenominator: boolean;
  isActive: boolean;
}

interface MachineShiftAssignmentRow {
  id?: number;
  shiftId: number;
  shiftName: string;
  shiftTimeLabel?: string;
  startDate: string;
  endDate: string;
  isActive: boolean;
}

const AdminPanel: React.FC = () => {
  const [showMachineForm, setShowMachineForm] = useState(false);
  const [scheduleFetched, setScheduleFetched] = useState(false);
  useEffect(() => {
    if (!showMachineForm) setScheduleFetched(false);
  }, [showMachineForm]);
  const navigate = useNavigate();
  const [isAuthenticated, setIsAuthenticated] = useState(false);
  const [employees, setEmployees] = useState<Employee[]>([]);
  const [machines, setMachines] = useState<Machine[]>([]);
  const [groupId, setGroupId] = useState<number | null>(null);
  const [workSessions, setWorkSessions] = useState<WorkSession[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [success, setSuccess] = useState<string | null>(null);
  const [selectedMachineId, setSelectedMachineId] = useState<number | null>(null);
  const [selectedMachineName, setSelectedMachineName] = useState<string>('');
  const [machineEmployees, setMachineEmployees] = useState<any[]>([]);
  const [showAllSessions, setShowAllSessions] = useState<boolean>(true);
  const [endedSessions, setEndedSessions] = useState<any[]>([]);
  const [activeTab, setActiveTab] = useState<'employees' | 'machines' | 'management' | 'reports' | 'reportCharts' | 'efficiency' | 'planning'>('employees');
  const [activeReportSubTab, setActiveReportSubTab] = useState<'daily' | 'performance' | 'machine-usage' | 'efficiency-analysis'>('daily');
  const [showReportSubMenu, setShowReportSubMenu] = useState(false);
  const [activeReportChartSubTab, setActiveReportChartSubTab] = useState<'capacity-charts' | 'machine-charts' | 'employee-charts' | 'production-charts' | 'tailoring-charts' | 'packaging-charts'>('machine-charts');
  
  const [showReportChartSubMenu, setShowReportChartSubMenu] = useState(false);
  // Yönetim alt menü görünürlüğü
  const [showManagementSubMenu, setShowManagementSubMenu] = useState(false);
  // Yönetim alt sekmesi
  const [managementSubTab, setManagementSubTab] = useState<'machine' | 'group' | 'employee' | 'shift' | 'admin'>('machine');
  const [adminUsers, setAdminUsers] = useState<{ id: number; username: string; isActive: boolean }[]>([]);
  const [showAdminUserModal, setShowAdminUserModal] = useState(false);
  const [editingAdminUser, setEditingAdminUser] = useState<{ id?: number; username: string; password: string; isActive: boolean } | null>(null);
  const [managedEmployees, setManagedEmployees] = useState<{ id: number; name: string; cardNumber: string; department?: string; position?: string; isActive: boolean }[]>([]);
  const [showEmployeeModal, setShowEmployeeModal] = useState(false);
  const [editingEmployee, setEditingEmployee] = useState<{ id?: number; name: string; cardNumber: string; department: string; position: string; password: string } | null>(null);
  
  // Planlama alt menü görünürlüğü
  const [showPlanningSubMenu, setShowPlanningSubMenu] = useState(false);
  // Planlama alt sekmesi
  const [planningSubTab, setPlanningSubTab] = useState<'productionOrders' | 'tailoringStations' | 'packagingStations'>('productionOrders');
  
  // Üretim Emirleri state'leri
  const [productionOrders, setProductionOrders] = useState<ProductionOrder[]>([]);
  const [orderFilter, setOrderFilter] = useState<'all' | 'Planned' | 'InProgress' | 'Completed'>('all');
  const [orderStartDate, setOrderStartDate] = useState<string>('');
  const [orderEndDate, setOrderEndDate] = useState<string>('');
  const [showOrderForm, setShowOrderForm] = useState(false);
  const [editingOrder, setEditingOrder] = useState<ProductionOrder | null>(null);
  const [viewingOrderDetail, setViewingOrderDetail] = useState<number | null>(null);
  const [orderDetail, setOrderDetail] = useState<any>(null);
  const [tailoringDetail, setTailoringDetail] = useState<any>(null); // YENİ: Terzilik detay
  const [packagingDetail, setPackagingDetail] = useState<any>(null); // YENİ: Paketleme detay

  // Vardiya CRUD state'leri
  const [shifts, setShifts] = useState<ShiftFE[]>([]);
  const [newShift, setNewShift] = useState<{ name: string; start: string; end: string; startDate: string; endDate: string; description?: string; isDefault: boolean }>({ name: '', start: '08:00', end: '16:00', startDate: '', endDate: '', description: '', isDefault: false });
  const [editRows, setEditRows] = useState<Record<number, { name: string; start: string; end: string; description?: string; startDate?: string; endDate?: string }>>({});
  const [isSavingShift, setIsSavingShift] = useState(false);
  const [showNewShift, setShowNewShift] = useState(false);
  const [togglingShiftId, setTogglingShiftId] = useState<number | null>(null);
  const [togglingDefaultShiftId, setTogglingDefaultShiftId] = useState<number | null>(null);
  const [editingShift, setEditingShift] = useState<ShiftFE | null>(null);
  const [showShiftBreaksModal, setShowShiftBreaksModal] = useState(false);
  const [shiftBreaks, setShiftBreaks] = useState<ShiftBreakFE[]>([]);
  const [newBreak, setNewBreak] = useState<{ name: string; start: string; end: string }>({ name: '', start: '12:00', end: '13:00' });
  
  // Mola yönetimi state'leri
  const [allShiftBreaks, setAllShiftBreaks] = useState<ShiftBreakFE[]>([]);
  const [editingBreak, setEditingBreak] = useState<ShiftBreakFE | null>(null);
  const [newBreakForTable, setNewBreakForTable] = useState<{ shiftId: number | null; name: string; start: string; end: string }>({ shiftId: null, name: '', start: '12:00', end: '13:00' });
  const [showNewBreakForm, setShowNewBreakForm] = useState(false);
  const [editBreakRows, setEditBreakRows] = useState<Record<number, { name: string; start: string; end: string }>>({});
  const [isSavingBreak, setIsSavingBreak] = useState(false);
  const [showMachineBreakPolicyModal, setShowMachineBreakPolicyModal] = useState(false);
  const [selectedMachineBreakPolicyMachine, setSelectedMachineBreakPolicyMachine] = useState<Machine | null>(null);
  const [machineBreakPolicyRows, setMachineBreakPolicyRows] = useState<MachineBreakPolicyRow[]>([]);
  const [machineBreakPolicyShiftGaps, setMachineBreakPolicyShiftGaps] = useState<{ shiftId: number; shiftName: string }[]>([]);
  const [savingMachineBreakPolicy, setSavingMachineBreakPolicy] = useState(false);
  const [showMachineShiftModal, setShowMachineShiftModal] = useState(false);
  const [selectedMachineShiftMachine, setSelectedMachineShiftMachine] = useState<Machine | null>(null);
  const [machineShiftRows, setMachineShiftRows] = useState<MachineShiftAssignmentRow[]>([]);
  const [machineShiftForm, setMachineShiftForm] = useState<{ startDate: string; endDate: string }>({ startDate: '', endDate: '' });
  const [machineShiftAddId, setMachineShiftAddId] = useState<string>('');
  const [savingMachineShift, setSavingMachineShift] = useState(false);


  // Terzilik İstasyonları state'leri
  const [tailoringStations, setTailoringStations] = useState<TailoringStation[]>([]);
  const [showTailoringForm, setShowTailoringForm] = useState(false);
  const [editingTailoring, setEditingTailoring] = useState<TailoringStation | null>(null);
  const [tailoringFilter, setTailoringFilter] = useState<'all' | 'Planned' | 'InProgress' | 'Completed'>('all');
  const [tailoringStartDate, setTailoringStartDate] = useState<string>('');
  const [tailoringEndDate, setTailoringEndDate] = useState<string>('');

  // Paketleme İstasyonları state'leri
  const [packagingStations, setPackagingStations] = useState<PackagingStation[]>([]);
  const [packagingFilter, setPackagingFilter] = useState<'all' | 'Planned' | 'InProgress' | 'Completed'>('all');
  const [packagingStartDate, setPackagingStartDate] = useState<string>('');
  const [packagingEndDate, setPackagingEndDate] = useState<string>('');
  const [showPackagingForm, setShowPackagingForm] = useState(false);
  const [editingPackaging, setEditingPackaging] = useState<PackagingStation | null>(null);

  // Makine CRUD state'leri
  // (showMachineForm state tanımı yukarıda var, burada tekrar tanımlanmasına gerek yok)
  const [editingMachine, setEditingMachine] = useState<Machine | null>(null);
  // Makine düzenleme modalı açıldığında schedule verilerini yükle ve set et


  // Verimlilik analizi filtreleri
  const [efficiencyFilters, setEfficiencyFilters] = useState({
    startDate: '2024-01-15',
    endDate: '2024-01-21',
    analysisType: 'employee' // 'employee' veya 'machine'
  });
  const [showEfficiencyData, setShowEfficiencyData] = useState(false);

  // Helpers
  const toApiTime = (hhmm: string) => (hhmm.length === 5 ? `${hhmm}:00` : hhmm);
  const fromApiTimeToHHMM = (t: string) => {
    // Beklenen format HH:mm[:ss]
    const parts = t.split(':');
    if (parts.length >= 2) return `${parts[0].padStart(2, '0')}:${parts[1].padStart(2, '0')}`;
    return t;
  };

  // API tarihlerini yerel saat olarak ele al
  // Backend ISO stringleri timezone bilgisi olmadan gönderiyor; bu yüzden doğrudan parse et
  const parseApiDate = (val: any) => {
    const s = typeof val === 'string' ? val : '';
    if (!s) return new Date();
    return new Date(s);
  };

  const formatDateTimeTR = (val: any) => {
    const d = parseApiDate(val);
    return d.toLocaleString('tr-TR', {
      day: '2-digit', month: '2-digit', year: 'numeric',
      hour: '2-digit', minute: '2-digit'
    });
  };

  const formatDurationHHMMSS = (start: any, end: any) => {
    if (!start || !end) return '-';
    const s = parseApiDate(start).getTime();
    const e = parseApiDate(end).getTime();
    const diff = Math.max(0, e - s);
    const hours = Math.floor(diff / (1000 * 60 * 60));
    const minutes = Math.floor((diff % (1000 * 60 * 60)) / (1000 * 60));
    const seconds = Math.floor((diff % (1000 * 60)) / 1000);
    return `${hours.toString().padStart(2, '0')}:${minutes.toString().padStart(2, '0')}:${seconds.toString().padStart(2, '0')}`;
  };

  const formatDurationFromMs = (diff: number) => {
    if (!diff || diff <= 0) return '-';
    const hours = Math.floor(diff / (1000 * 60 * 60));
    const minutes = Math.floor((diff % (1000 * 60 * 60)) / (1000 * 60));
    const seconds = Math.floor((diff % (1000 * 60)) / 1000);
    return `${hours.toString().padStart(2, '0')}:${minutes.toString().padStart(2, '0')}:${seconds
      .toString()
      .padStart(2, '0')}`;
  };

  const formatHoursAsMinutes = (hours: number) => `${Math.max(0, Math.round(Number(hours || 0) * 60))} dk`;

  const startOfToday = () => {
    const d = new Date();
    d.setHours(0, 0, 0, 0);
    return d.getTime();
  };
  const todayStartTimestamp = startOfToday();

  useEffect(() => {
    const adminAuth = localStorage.getItem('adminAuth');
    if (adminAuth !== 'true') {
      navigate('/admin');
    } else {
      setIsAuthenticated(true);
    }
  }, [navigate]);

  useEffect(() => {
    const authStatus = localStorage.getItem('adminAuth');
    if (authStatus === 'true') {
      setIsAuthenticated(true);
      loadDashboardData();
    } else {
      setLoading(false);
    }
  }, []);

  const [groups, setGroups] = useState<{ id: number; name: string }[]>([]);
    useEffect(() => {
      fetch(`${API_BASE_URL}/machinegroups`)
        .then(res => res.ok ? res.json() : [])
        .then(data => setGroups(Array.isArray(data) ? data : []))
        .catch(() => setGroups([]));
    }, []);

  // Gerçek zamanlı sayaç güncelleme (aktif oturumlardan tabloyu sıfırdan kur)
  useEffect(() => {
    const interval = setInterval(async () => {
      try {
        const [activeSessionsRes, employeesRes, machinesRes, activeClockInsRes] = await Promise.all([
          fetch(apiUrl('/api/worksessions/active')),
          fetch(apiUrl('/api/employees')),
          fetch(apiUrl('/api/machines')),
          fetch(apiUrl('/api/employeeclockins/active')), // ClockIn'leri de al
          fetch(apiUrl('/api/worksessions/ended'))
        ]);

        if (!activeSessionsRes.ok) throw new Error('Aktif oturumlar yüklenemedi.');
        if (!employeesRes.ok) throw new Error('Çalışan verileri yüklenemedi.');
        if (!machinesRes.ok) throw new Error('Makine verileri yüklenemedi.');
        if (!activeClockInsRes.ok) throw new Error('Aktif giriş yapan çalışan verileri yüklenemedi.');

        setLoading(false); // Yüklenme durumunu sonlandır

        const [activeSessions, employeesAll, machinesAll, activeClockIns] = await Promise.all([
          activeSessionsRes.json(), employeesRes.json(), machinesRes.json(), 
          activeClockInsRes.ok ? activeClockInsRes.json() : []
        ]);

        // Aktif WorkSession'ı olan veya ClockIn yapmış çalışanları göster
        const clockedInEmployeeIds = new Set(activeClockIns.map((ci: any) => ci.employeeId));
        const activeSessionEmployeeIds = new Set(activeSessions.map((s: any) => s.employeeId ?? s.EmployeeId));
        const clockInMap = new Map(activeClockIns.map((ci: any) => [ci.employeeId, ci.clockInTime]));

        const normalizeUtcString = (val?: string | null) => {
          if (!val) return undefined;
          const hasTZ = /Z$/i.test(val) || /[\+\-]\d{2}:?\d{2}$/.test(val);
          return hasTZ ? val : `${val}Z`;
        };
        
        const allEmployees: Employee[] = employeesAll
          .filter((emp: any) => clockedInEmployeeIds.has(emp.id) || activeSessionEmployeeIds.has(emp.id)) // ClockIn yapmış veya aktif WorkSession'ı olanlar
          .map((emp: any) => {
            const activeSession = activeSessions.find((s: any) => (s.employeeId ?? s.EmployeeId) === emp.id);
            const machineId = activeSession ? (activeSession.machineId ?? activeSession.MachineId) : undefined;
            const mac = machineId ? machinesAll.find((m: any) => m.id === machineId) : undefined;
            const rawClockIn = clockInMap.get(emp.id) as string | undefined;
            const clockInTime = normalizeUtcString(rawClockIn);
            
            return {
              id: emp.id,
              name: emp.name,
              cardNumber: emp.cardNumber,
              department: emp.department,
              position: emp.position,
              currentMachine: mac?.name,
              workStartTime: activeSession ? parseApiDate(activeSession.startTime ?? activeSession.StartTime).toLocaleTimeString('tr-TR', { hour: '2-digit', minute: '2-digit' }) : undefined,
              workEndTime: undefined,
              totalWorkTime: '00:00:00',
              sessionStartTime: activeSession ? (activeSession.startTime ?? activeSession.StartTime) : undefined,
              clockInTime: clockInTime, // Sabah kart okutma zamanı
              isActive: !!activeSession, // Aktif WorkSession varsa "Çalışıyor", yoksa "Boşta"
            } as Employee;
          });

        setMachines(machinesAll);
        setEmployees(allEmployees);
        setWorkSessions(activeSessions); // ÖNEMLİ: workSessions state'ini güncelle!


        if (showAllSessions) {
          const endedRes = await fetch(apiUrl('/api/worksessions/ended'));
          if (endedRes.ok) setEndedSessions(await endedRes.json());
        }
      } catch (error) {
        console.error('Error updating employee status:', error);
      }
    }, 5000); // 5 saniyede bir güncelle

    return () => clearInterval(interval);
  }, []);

  // endedSessions artık loadDashboardData'da yükleniyor


  // Üretim emirlerini yükle
  useEffect(() => {
    if (activeTab === 'planning' && planningSubTab === 'productionOrders') {
      loadProductionOrders();
    }
  }, [activeTab, planningSubTab, orderFilter, orderStartDate, orderEndDate]);

  // Terzilik istasyonlarını yükle
  useEffect(() => {
    if (activeTab === 'planning' && planningSubTab === 'tailoringStations') {
      loadTailoringStations();
    }
  }, [activeTab, planningSubTab, tailoringStartDate, tailoringEndDate]);

  // Paketleme istasyonlarını yükle
  useEffect(() => {
    if (activeTab === 'planning' && planningSubTab === 'packagingStations') {
      loadPackagingStations();
    }
  }, [activeTab, planningSubTab, packagingStartDate, packagingEndDate]);

  //Hangi makine için popup
  const [showMachineAssignModal, setShowMachineAssignModal] = useState(false);
  const [localAssignedMachineId, setLocalAssignedMachineId] = useState<number | null>(() => {
    const val = localStorage.getItem('assignedMachineId');
    return val ? Number(val) : null;
  });
  const handleAssignMachine = (id: number) => {
    setLocalAssignedMachineId(id);
    if (id === null) {
    localStorage.removeItem('assignedMachineId');
    } else {
      localStorage.setItem('assignedMachineId', String(id));
    }
  };

  // Vardiya CRUD functions
  const loadShifts = async () => {
    try {
      const res = await fetch(apiUrl('/api/shifts'));
      if (res.ok) {
        const data = await res.json();
        const mapped: ShiftFE[] = data.map((s: any) => ({
          id: s.id,
          name: s.name,
          startTime: typeof s.startTime === 'string' ? s.startTime : `${String(s.startTime?.hour ?? '08').padStart(2, '0')}:${String(s.startTime?.minute ?? '00').padStart(2, '0')}:00`,
          endTime: typeof s.endTime === 'string' ? s.endTime : `${String(s.endTime?.hour ?? '16').padStart(2, '0')}:${String(s.endTime?.minute ?? '00').padStart(2, '0')}:00`,
          description: s.description,
          isActive: s.isActive ?? true,
          isDefault: s.isDefault ?? false,
          startDate: s.startDate ? s.startDate.substring(0, 10) : '',
          endDate: s.endDate ? s.endDate.substring(0, 10) : ''
        }));
        setShifts(mapped);
      } else {
        setError('Vardiyalar alınamadı');
      }
    } catch (e) {
      setError('Vardiyalar yüklenirken hata oluştu');
    }
  };
  
  // Vardiya molalarını yükle
  const loadShiftBreaks = async (shiftId: number) => {
    try {
      const res = await fetch(apiUrl(`/shiftbreaks/shift/${shiftId}`));
      if (res.ok) {
        const breaks: ShiftBreakFE[] = await res.json();
        setShiftBreaks(breaks.map(b => ({
          ...b,
          startTime: fromApiTimeToHHMM(b.startTime) + ':00',
          endTime: fromApiTimeToHHMM(b.endTime) + ':00'
        })));
      } else {
        setShiftBreaks([]);
      }
    } catch (e) {
      console.error('Molalar yüklenemedi:', e);
      setShiftBreaks([]);
    }
  };

  const createShift = async () => {
    if (!newShift.name.trim()) { setError('Vardiya adı gerekli'); return; }
    if (!newShift.start || !newShift.end) { setError('Başlangıç ve bitiş saatleri gerekli'); return; }
    if (!newShift.startDate || !newShift.endDate) { setError('Başlangıç ve bitiş tarihi gerekli'); return; }
    setIsSavingShift(true);
    try {
      const body = {
        name: newShift.name.trim(),
        startTime: toApiTime(newShift.start),
        endTime: toApiTime(newShift.end),
        startDate: newShift.startDate,
        endDate: newShift.endDate,
        description: newShift.description || '',
        isDefault: newShift.isDefault
      };
      const res = await fetch(`${API_BASE_URL}/shifts`, {
        method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body)
      });
      if (res.ok) {
        setSuccess('Vardiya oluşturuldu');
        setNewShift({ name: '', start: '08:00', end: '16:00', startDate: '', endDate: '', description: '', isDefault: false });
        await loadShifts();
      } else {
        const msg = await res.text(); setError(`Vardiya oluşturma başarısız: ${msg}`);
      }
    } catch (e) {
      setError('Vardiya oluştururken hata oluştu');
    } finally { setIsSavingShift(false); }
  };

  const startEditShift = async (s: ShiftFE) => {
    setEditingShift({
      ...s,
      startDate: s.startDate || '',
      endDate: s.endDate || '',
    });
    setShowShiftBreaksModal(true);
  };

  const cancelEditShift = (id: number) => {
    setEditRows(prev => { const c = { ...prev }; delete c[id]; return c; });
  };

  const saveShift = async (id: number) => {
    const row = editRows[id];
    if (!row) return;
    if (!row.name.trim() || !row.start || !row.end) { setError('Ad, başlangıç ve bitiş zorunlu'); return; }
    setIsSavingShift(true);
    try {
      // Vardiyayı güncelle
      const body = { 
        name: row.name.trim(), 
        startTime: toApiTime(row.start), 
        endTime: toApiTime(row.end), 
        description: row.description || '', 
        startDate: row.startDate || null,
        endDate: row.endDate || null,
        isActive: shifts.find(s => s.id === id)?.isActive ?? true,
        isDefault: shifts.find(s => s.id === id)?.isDefault ?? false
      };
      const res = await fetch(apiUrl(`/shifts/${id}`), { method: 'PUT', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) });
      if (res.ok) {
        setSuccess('Vardiya güncellendi');
        cancelEditShift(id);
        setShowShiftBreaksModal(false);
        await loadShifts();
      } else {
        const msg = await res.text(); setError(`Güncelleme başarısız: ${msg}`);
      }
    } catch (e) { setError('Vardiya güncellenirken hata'); }
    finally { setIsSavingShift(false); }
  };

  const deleteShift = async (id: number) => {
    if (!confirm('Bu vardiyayı silmek istiyor musunuz?')) return;
    try {
      const res = await fetch(apiUrl(`/shifts/${id}`), { method: 'DELETE' });
      if (res.ok) { 
        setSuccess('Vardiya silindi'); 
        await loadShifts(); 
      } else { 
        const errorText = await res.text(); 
        console.error('Vardiya silme hatası:', errorText);
        setError(`Silme başarısız: ${errorText}`); 
      }
    } catch (e) { 
      console.error('Vardiya silme exception:', e);
      setError('Vardiya silinirken hata'); 
    }
  };

  // Mola yönetimi fonksiyonları
  const loadAllShiftBreaks = async (): Promise<ShiftBreakFE[]> => {
    try {
      // Önce vardiyaları yükle
      const shiftsRes = await fetch(apiUrl('/api/shifts'));
      if (!shiftsRes.ok) {
        setAllShiftBreaks([]);
        return [];
      }
      const shiftsData: any[] = await shiftsRes.json();
      
      // Tüm vardiyaları yükle ve her birinin molalarını al
      const allBreaks: ShiftBreakFE[] = [];
      for (const shift of shiftsData) {
        const res = await fetch(apiUrl(`/shiftbreaks/shift/${shift.id}`));
        if (res.ok) {
          const breaks: ShiftBreakFE[] = await res.json();
          allBreaks.push(...breaks.map(b => ({
            id: b.id, // ID'yi açıkça kopyala
            shiftId: b.shiftId,
            name: b.name,
            startTime: fromApiTimeToHHMM(b.startTime) + ':00',
            endTime: fromApiTimeToHHMM(b.endTime) + ':00',
            isActive: b.isActive ?? true
          })));
        }
      }
      setAllShiftBreaks(allBreaks);
      return allBreaks;
    } catch (e) {
      console.error('Molalar yüklenemedi:', e);
      setAllShiftBreaks([]);
      return [];
    }
  };

  const openMachineBreakPolicyModal = async (machine: Machine) => {
    try {
      const [breaks, shiftRes, policyRes, assignmentRes] = await Promise.all([
        loadAllShiftBreaks(),
        fetch(apiUrl('/api/shifts')),
        fetch(`${API_BASE_URL}/machinebreakpolicies/machine/${machine.id}`),
        fetch(`${API_BASE_URL}/machineshiftassignments/machine/${machine.id}`)
      ]);

      const shiftsData = shiftRes.ok ? await shiftRes.json() : [];
      const existingPolicies = policyRes.ok ? await policyRes.json() : [];
      const assignments = assignmentRes.ok ? await assignmentRes.json() : [];
      const assignedShiftIds = new Set<number>(
        (assignments || [])
          .filter((a: any) => a.isActive)
          .map((a: any) => Number(a.shiftId))
          .filter((id: number) => !Number.isNaN(id))
      );
      const shiftNameMap = new Map<number, string>(shiftsData.map((s: any) => [s.id, s.name]));
      const policyMap = new Map<number, any>(existingPolicies.map((p: any) => [p.shiftBreakId, p]));

      const policyRows = breaks
        .filter((b): b is ShiftBreakFE & { id: number } => typeof b.id === 'number')
        .filter((b) => assignedShiftIds.has(b.shiftId ?? 0))
        .map((b) => ({
          shiftBreakId: b.id!,
          shiftId: b.shiftId ?? 0,
          shiftName: shiftNameMap.get(b.shiftId ?? 0) ?? 'Vardiya',
          breakName: b.name,
          startTime: b.startTime,
          endTime: b.endTime,
          includeInDenominator: policyMap.get(b.id!)?.includeInDenominator ?? true,
          isActive: policyMap.get(b.id!)?.isActive ?? true
        }))
        .sort((a, b) => a.shiftName.localeCompare(b.shiftName) || a.startTime.localeCompare(b.startTime));

      setMachineBreakPolicyRows(policyRows);
      setMachineBreakPolicyShiftGaps(
        Array.from(assignedShiftIds)
          .filter((shiftId) => !policyRows.some((row) => row.shiftId === shiftId))
          .map((shiftId) => ({
            shiftId,
            shiftName: shiftNameMap.get(shiftId) ?? `Vardiya ${shiftId}`,
          }))
          .sort((a, b) => a.shiftName.localeCompare(b.shiftName))
      );

      setSelectedMachineBreakPolicyMachine(machine);
      setShowMachineBreakPolicyModal(true);
    } catch (err) {
      console.error('Makine mola politikaları yüklenemedi:', err);
      setError('Makine mola politikaları yüklenemedi');
    }
  };

  const mapShiftAssignmentRow = (a: any, shiftMeta?: ShiftFE): MachineShiftAssignmentRow => ({
    id: a.id,
    shiftId: a.shiftId,
    shiftName: shiftMeta?.name ?? a.shiftName ?? 'Vardiya',
    shiftTimeLabel: shiftMeta
      ? `${shiftMeta.startTime.substring(0, 5)} - ${shiftMeta.endTime.substring(0, 5)}`
      : undefined,
    startDate: a.startDate ? a.startDate.substring(0, 10) : '',
    endDate: a.endDate ? a.endDate.substring(0, 10) : '',
    isActive: a.isActive ?? true,
  });

  const dedupeMachineShiftAssignments = (assignments: any[], shiftsData: ShiftFE[]): MachineShiftAssignmentRow[] => {
    const shiftMap = new Map<number, ShiftFE>(shiftsData.map((s) => [s.id!, s]));
    const byShiftId = new Map<number, any>();
    (assignments || []).forEach((a) => {
      const shiftId = Number(a.shiftId);
      const existing = byShiftId.get(shiftId);
      if (!existing) {
        byShiftId.set(shiftId, a);
        return;
      }
      const preferCurrent = (a.isActive && !existing.isActive)
        || (a.isActive === existing.isActive && new Date(a.createdAt).getTime() > new Date(existing.createdAt).getTime());
      if (preferCurrent) {
        byShiftId.set(shiftId, a);
      }
    });
    return Array.from(byShiftId.values())
      .map((a) => mapShiftAssignmentRow(a, shiftMap.get(Number(a.shiftId))))
      .sort((a, b) => a.shiftName.localeCompare(b.shiftName));
  };

  const openMachineShiftModal = async (machine: Machine) => {
    try {
      const [shiftRes, assignmentRes] = await Promise.all([
        fetch(apiUrl('/api/shifts')),
        fetch(`${API_BASE_URL}/machineshiftassignments/machine/${machine.id}`)
      ]);

      const shiftsData: ShiftFE[] = shiftRes.ok ? await shiftRes.json() : [];
      const existingAssignments = assignmentRes.ok ? await assignmentRes.json() : [];
      const rows = dedupeMachineShiftAssignments(
        existingAssignments.filter((a: any) => a.isActive),
        shiftsData
      );

      setShifts(shiftsData);
      setMachineShiftRows(rows);
      setMachineShiftAddId('');

      const dateSource = rows[0] || (existingAssignments || []).find((a: any) => a.isActive) || (existingAssignments || [])[0];
      const today = new Date().toISOString().slice(0, 10);
      const defaultStart = machine.scheduleStartDate
        ? String(machine.scheduleStartDate).substring(0, 10)
        : today;
      const defaultEnd = machine.scheduleEndDate
        ? String(machine.scheduleEndDate).substring(0, 10)
        : defaultStart;
      setMachineShiftForm({
        startDate: dateSource?.startDate ? String(dateSource.startDate).substring(0, 10) : defaultStart,
        endDate: dateSource?.endDate ? String(dateSource.endDate).substring(0, 10) : defaultEnd,
      });

      setSelectedMachineShiftMachine(machine);
      setShowMachineShiftModal(true);
    } catch (err) {
      console.error('Makine vardiya atamaları yüklenemedi:', err);
      setError('Makine vardiya atamaları yüklenemedi');
    }
  };

  const addMachineShiftRow = () => {
    const shiftId = Number(machineShiftAddId);
    if (Number.isNaN(shiftId)) {
      setError('Eklenecek vardiyayı seçin');
      return;
    }
    if (machineShiftRows.some((row) => row.shiftId === shiftId)) {
      setError('Bu vardiya zaten listede');
      return;
    }
    const shift = shifts.find((s) => s.id === shiftId);
    if (!shift) return;
    const today = new Date().toISOString().slice(0, 10);
    const startDate = machineShiftForm.startDate || today;
    const endDate = machineShiftForm.endDate || startDate;
    if (!machineShiftForm.endDate) {
      setMachineShiftForm((prev) => ({ ...prev, startDate, endDate }));
    }
    setMachineShiftRows((prev) => [...prev, {
      shiftId,
      shiftName: shift.name,
      shiftTimeLabel: `${shift.startTime.substring(0, 5)} - ${shift.endTime.substring(0, 5)}`,
      startDate,
      endDate,
      isActive: true,
    }].sort((a, b) => a.shiftName.localeCompare(b.shiftName)));
    setMachineShiftAddId('');
  };

  const removeMachineShiftRow = (shiftId: number) => {
    setMachineShiftRows((prev) => prev.filter((row) => row.shiftId !== shiftId));
  };

  const buildMachineShiftRowsForSave = (): MachineShiftAssignmentRow[] => {
    const startDate = machineShiftForm.startDate || new Date().toISOString().slice(0, 10);
    const endDate = machineShiftForm.endDate || startDate;
    let rows = [...machineShiftRows];
    const pendingId = Number(machineShiftAddId);
    if (!Number.isNaN(pendingId) && !rows.some((row) => row.shiftId === pendingId)) {
      const shift = shifts.find((s) => s.id === pendingId);
      if (shift) {
        rows = [...rows, {
          shiftId: pendingId,
          shiftName: shift.name,
          shiftTimeLabel: `${shift.startTime.substring(0, 5)} - ${shift.endTime.substring(0, 5)}`,
          startDate,
          endDate,
          isActive: true,
        }].sort((a, b) => a.shiftName.localeCompare(b.shiftName));
      }
    }
    return rows;
  };

  const saveMachineShiftAssignment = async () => {
    if (!selectedMachineShiftMachine) return;

    const rowsToSave = buildMachineShiftRowsForSave();

    if (rowsToSave.length > 0 && (!machineShiftForm.startDate || !machineShiftForm.endDate)) {
      setError('Atama için başlangıç ve bitiş tarihi gerekli');
      return;
    }

    const startDate = machineShiftForm.startDate || new Date().toISOString().slice(0, 10);
    const endDate = machineShiftForm.endDate || startDate;

    if (startDate > endDate) {
      setError('Başlangıç tarihi bitiş tarihinden sonra olamaz');
      return;
    }

    setSavingMachineShift(true);
    try {
      const res = await fetch(apiUrl(`/machineshiftassignments/machine/${selectedMachineShiftMachine.id}/sync`), {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          startDate,
          endDate,
          assignments: rowsToSave.map((row) => ({
            shiftId: row.shiftId,
            isActive: row.isActive,
          })),
        }),
      });

      if (!res.ok) {
        const errText = await res.text();
        throw new Error(errText || `Kayıt başarısız (HTTP ${res.status})`);
      }

      const data = await res.json();
      setMachineShiftRows(dedupeMachineShiftAssignments(
        (data || []).filter((a: any) => a.isActive),
        shifts
      ));
      setMachineShiftAddId('');

      setSuccess(
        rowsToSave.length > 0
          ? `${selectedMachineShiftMachine.name}: ${rowsToSave.map((r) => r.shiftName).join(', ')} (${startDate} – ${endDate}) kaydedildi`
          : 'Atamalar kaldırıldı; makine varsayılan vardiyayı kullanacak'
      );
      setShowMachineShiftModal(false);
      setSelectedMachineShiftMachine(null);
    } catch (err: any) {
      setError(err?.message || 'Makine vardiya ataması kaydedilemedi');
    } finally {
      setSavingMachineShift(false);
    }
  };

  const saveMachineBreakPolicies = async () => {
    if (!selectedMachineBreakPolicyMachine) return;

    setSavingMachineBreakPolicy(true);
    try {
      const payload = machineBreakPolicyRows.map(row => ({
        shiftBreakId: row.shiftBreakId,
        includeInDenominator: row.includeInDenominator,
        isActive: row.isActive
      }));

      const res = await fetch(`${API_BASE_URL}/machinebreakpolicies/machine/${selectedMachineBreakPolicyMachine.id}/bulk`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(payload)
      });

      if (!res.ok) {
        throw new Error(await res.text());
      }

      setSuccess('Makine mola politikaları kaydedildi');
      setShowMachineBreakPolicyModal(false);
      setSelectedMachineBreakPolicyMachine(null);
    } catch (err: any) {
      setError(err?.message || 'Makine mola politikaları kaydedilemedi');
    } finally {
      setSavingMachineBreakPolicy(false);
    }
  };

  const createShiftBreak = async () => {
    if (!newBreakForTable.shiftId) { setError('Vardiya seçiniz'); return; }
    if (!newBreakForTable.name.trim()) { setError('Mola adı gerekli'); return; }
    if (!newBreakForTable.start || !newBreakForTable.end) { setError('Başlangıç ve bitiş saatleri gerekli'); return; }
    setIsSavingBreak(true);
    try {
      const body = {
        shiftId: newBreakForTable.shiftId,
        name: newBreakForTable.name.trim(),
        startTime: toApiTime(newBreakForTable.start),
        endTime: toApiTime(newBreakForTable.end)
      };
      const res = await fetch(`${API_BASE_URL}/shiftbreaks`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(body)
      });
      if (res.ok) {
        setSuccess('Mola oluşturuldu');
        setNewBreakForTable({ shiftId: null, name: '', start: '12:00', end: '13:00' });
        setShowNewBreakForm(false);
        await loadAllShiftBreaks();
      } else {
        const msg = await res.text();
        setError(`Mola oluşturma başarısız: ${msg}`);
      }
    } catch (e) {
      setError('Mola oluştururken hata oluştu');
    } finally {
      setIsSavingBreak(false);
    }
  };

  const startEditBreak = (breakItem: ShiftBreakFE) => {
    setEditBreakRows(prev => ({
      ...prev,
      [breakItem.id!]: {
        name: breakItem.name,
        start: fromApiTimeToHHMM(breakItem.startTime),
        end: fromApiTimeToHHMM(breakItem.endTime)
      }
    }));
  };

  const cancelEditBreak = (id: number) => {
    setEditBreakRows(prev => {
      const c = { ...prev };
      delete c[id];
      return c;
    });
  };

  const saveBreak = async (id: number) => {
    const row = editBreakRows[id];
    if (!row) return;
    if (!row.name.trim() || !row.start || !row.end) {
      setError('Ad, başlangıç ve bitiş zorunlu');
      return;
    }
    setIsSavingBreak(true);
    try {
      const body = {
        name: row.name.trim(),
        startTime: toApiTime(row.start),
        endTime: toApiTime(row.end)
      };
      const res = await fetch(apiUrl(`/shiftbreaks/${id}`), {
        method: 'PUT',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(body)
      });
      if (res.ok) {
        setSuccess('Mola güncellendi');
        cancelEditBreak(id);
        await loadAllShiftBreaks();
      } else {
        const msg = await res.text();
        setError(`Güncelleme başarısız: ${msg}`);
      }
    } catch (e) {
      setError('Mola güncellenirken hata');
    } finally {
      setIsSavingBreak(false);
    }
  };

  const deleteShiftBreak = async (id: number | undefined) => {
    if (!id) {
      setError('Mola ID bulunamadı');
      return;
    }
    if (!confirm('Bu molayı silmek istiyor musunuz?')) return;
    try {
      const res = await fetch(apiUrl(`/shiftbreaks/${id}`), { method: 'DELETE' });
      if (res.ok) {
        setSuccess('Mola silindi');
        await loadAllShiftBreaks();
      } else {
        const errorText = await res.text();
        console.error('Mola silme hatası:', errorText, 'ID:', id);
        setError(`Silme başarısız: ${errorText}`);
      }
    } catch (e) {
      console.error('Mola silme exception:', e, 'ID:', id);
      setError('Mola silinirken hata');
    }
  };

  const loadAdminUsers = async () => {
    try {
      const res = await fetch(apiUrl('/api/adminusers'));
      if (!res.ok) throw new Error('Yönetici hesapları yüklenemedi.');
      const data = await res.json();
      setAdminUsers(Array.isArray(data) ? data : []);
    } catch (err) {
      console.error(err);
      setError('Yönetici hesapları yüklenemedi.');
    }
  };

  const saveAdminUser = async () => {
    if (!editingAdminUser?.username.trim()) {
      setError('Kullanıcı adı zorunludur.');
      return;
    }
    if (!editingAdminUser.id && !editingAdminUser.password.trim()) {
      setError('Yeni kullanıcı için şifre zorunludur.');
      return;
    }

    try {
      if (editingAdminUser.id) {
        const body: Record<string, unknown> = {
          username: editingAdminUser.username.trim(),
          isActive: editingAdminUser.isActive,
        };
        if (editingAdminUser.password.trim()) {
          body.password = editingAdminUser.password;
        }
        const res = await fetch(apiUrl(`/api/adminusers/${editingAdminUser.id}`), {
          method: 'PUT',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify(body),
        });
        if (!res.ok) throw new Error('Güncelleme başarısız.');
      } else {
        const res = await fetch(apiUrl('/api/adminusers'), {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({
            username: editingAdminUser.username.trim(),
            password: editingAdminUser.password,
            isActive: editingAdminUser.isActive,
          }),
        });
        if (!res.ok) {
          const msg = await res.text();
          throw new Error(msg || 'Kayıt başarısız.');
        }
      }

      setShowAdminUserModal(false);
      setEditingAdminUser(null);
      await loadAdminUsers();
      setSuccess('Yönetici hesabı kaydedildi.');
    } catch (err: any) {
      setError(err?.message || 'Yönetici hesabı kaydedilemedi.');
    }
  };

  const deactivateAdminUser = async (id: number) => {
    if (!window.confirm('Bu yönetici hesabını pasifleştirmek istiyor musunuz?')) return;
    try {
      const res = await fetch(apiUrl(`/api/adminusers/${id}`), { method: 'DELETE' });
      if (!res.ok) throw new Error('Pasifleştirme başarısız.');
      await loadAdminUsers();
      setSuccess('Yönetici hesabı pasifleştirildi.');
    } catch (err) {
      setError('Yönetici hesabı pasifleştirilemedi.');
    }
  };

  const loadManagedEmployees = async () => {
    try {
      const res = await fetch(apiUrl('/api/employees'));
      if (!res.ok) throw new Error('Çalışanlar yüklenemedi.');
      const data = await res.json();
      setManagedEmployees(Array.isArray(data) ? data : []);
    } catch (err) {
      console.error(err);
      setError('Çalışanlar yüklenemedi.');
    }
  };

  const saveManagedEmployee = async () => {
    if (!editingEmployee?.name.trim()) {
      setError('Ad soyad zorunludur.');
      return;
    }
    if (!editingEmployee.cardNumber.trim()) {
      setError('Kart numarası zorunludur.');
      return;
    }
    if (!editingEmployee.id && !editingEmployee.password.trim()) {
      setError('Yeni çalışan için şifre zorunludur.');
      return;
    }

    try {
      if (editingEmployee.id) {
        const body: Record<string, unknown> = {
          id: editingEmployee.id,
          name: editingEmployee.name.trim(),
          cardNumber: editingEmployee.cardNumber.trim(),
          department: editingEmployee.department.trim() || null,
          position: editingEmployee.position.trim() || null,
          password: editingEmployee.password.trim() || undefined,
        };
        if (!body.password) {
          const existingRes = await fetch(apiUrl(`/api/employees/${editingEmployee.id}`));
          if (existingRes.ok) {
            const existing = await existingRes.json();
            body.password = existing.password || '';
          }
        }
        const res = await fetch(apiUrl(`/api/employees/${editingEmployee.id}`), {
          method: 'PUT',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify(body),
        });
        if (!res.ok) throw new Error('Güncelleme başarısız.');
      } else {
        const res = await fetch(apiUrl('/api/employees'), {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({
            name: editingEmployee.name.trim(),
            cardNumber: editingEmployee.cardNumber.trim(),
            department: editingEmployee.department.trim() || null,
            position: editingEmployee.position.trim() || null,
            password: editingEmployee.password,
            isActive: true,
          }),
        });
        if (!res.ok) {
          const msg = await res.text();
          throw new Error(msg || 'Kayıt başarısız.');
        }
      }

      setShowEmployeeModal(false);
      setEditingEmployee(null);
      await loadManagedEmployees();
      await loadDashboardData();
      setSuccess('Çalışan kaydedildi.');
    } catch (err: any) {
      setError(err?.message || 'Çalışan kaydedilemedi.');
    }
  };

  const deactivateManagedEmployee = async (id: number) => {
    if (!window.confirm('Bu çalışanı pasifleştirmek istiyor musunuz?')) return;
    try {
      const res = await fetch(apiUrl(`/api/employees/${id}`), { method: 'DELETE' });
      if (!res.ok) throw new Error('Pasifleştirme başarısız.');
      await loadManagedEmployees();
      await loadDashboardData();
      setSuccess('Çalışan pasifleştirildi.');
    } catch (err) {
      setError('Çalışan pasifleştirilemedi.');
    }
  };

  // Yönetim sekmesi görünür olduğunda ilgili verileri yükle
  useEffect(() => {
    if (activeTab === 'management' && managementSubTab === 'shift') {
      loadShifts().then(() => {
        loadAllShiftBreaks();
      });
    }
    if (activeTab === 'management' && managementSubTab === 'employee') {
      loadManagedEmployees();
    }
    if (activeTab === 'management' && managementSubTab === 'admin') {
      loadAdminUsers();
    }
  }, [activeTab, managementSubTab]);

  const handleLogout = () => {
    localStorage.removeItem('adminAuth');
    localStorage.removeItem('adminUser');
    setIsAuthenticated(false);
    navigate('/admin');
  };

  const loadDashboardData = async () => {
    setLoading(true);
    try {
      // Gerçek API çağrıları
      const [employeesResponse, machinesResponse, activeClockInsResponse] = await Promise.all([
        fetch(apiUrl('/api/employees')),
        fetch(apiUrl('/api/machines')),
        fetch(apiUrl('/api/employeeclockins/active'))
      ]);

      if (!employeesResponse.ok) {
        throw new Error('Çalışan verileri yüklenemedi.');
      }
      if (!machinesResponse.ok) {
        throw new Error('Makine verileri yüklenemedi.');
      }
      if (!activeClockInsResponse.ok) {
        throw new Error('Aktif giriş yapan çalışan verileri yüklenemedi.');
      }

      const employeesData = await employeesResponse.json();
      const machinesData = await machinesResponse.json();
      const activeClockIns = await activeClockInsResponse.json();
      
      // Aktif WorkSession'ları al
      const activeSessionsResponse = await fetch(apiUrl('/api/worksessions/active'));
      const activeSessions = activeSessionsResponse.ok ? await activeSessionsResponse.json() : [];

      // Sonlanan WorkSession'ları al (son 7 gün)
      const endDate = new Date();
      const startDate = new Date();
      startDate.setDate(startDate.getDate() - 7);
      const endedSessionsResponse = await fetch(apiUrl(`/worksessions/ended?start=${startDate.toISOString()}&end=${endDate.toISOString()}`));
      const endedSessions = endedSessionsResponse.ok ? await endedSessionsResponse.json() : [];
      setEndedSessions(endedSessions);

      // SADECE KART OKUTMUŞ ÇALIŞANLARI GÖSTER (ClockIn olanlar)
      const clockedInEmployeeIds = new Set(activeClockIns.map((ci: any) => ci.employeeId));
      const clockInMap = new Map(activeClockIns.map((ci: any) => [ci.employeeId, ci.clockInTime]));
      
      const employeesWithStatus = employeesData
        .filter((employee: any) => clockedInEmployeeIds.has(employee.id)) // Sadece ClockIn yapmış olanlar
        .map((employee: any) => {
          const activeSession = activeSessions.find((session: any) => session.employeeId === employee.id || session.EmployeeId === employee.id);
          const activeMachineId = activeSession ? (activeSession.machineId ?? activeSession.MachineId) : undefined;
          const activeMachine = activeMachineId ? machinesData.find((m: any) => m.id === activeMachineId) : undefined;
          const clockInTime = clockInMap.get(employee.id);

          return {
            id: employee.id,
            name: employee.name,
            cardNumber: employee.cardNumber,
            department: employee.department,
            position: employee.position,
            currentMachine: activeMachine ? activeMachine.name : undefined,
            workStartTime: activeSession ? parseApiDate(activeSession.startTime ?? activeSession.StartTime).toLocaleTimeString('tr-TR', { hour: '2-digit', minute: '2-digit' }) : undefined,
            workEndTime: activeSession ? undefined : undefined,
            totalWorkTime: '00:00:00',
            sessionStartTime: activeSession ? (activeSession.startTime ?? activeSession.StartTime) : undefined,
            clockInTime: clockInTime, // Sabah kart okutma zamanı
            isActive: !!activeSession // Aktif WorkSession varsa "Çalışıyor", yoksa "Boşta"
          } as Employee;
        });

      // SADECE KART OKUTMUŞ ÇALIŞANLARI listele
      setEmployees(employeesWithStatus);
      // WorkSessions state'ini güncelle
      setWorkSessions(activeSessions);
      // Makine listesini PLC durumu ile zenginleştir
      let enriched = machinesData as any[];
      try {
        const plcRes = await fetch(apiUrl('/api/plc/machines'));
        if (plcRes.ok) {
          const plc = await plcRes.json();
          enriched = machinesData.map((m: any) => {
            const p = plc.find((x: any) => x.machineId === m.id);
            return {
              ...m,
              isRunning: p ? p.isRunning : false,
              isConnected: p ? p.isConnected : false
            };
          });
        }
      } catch { /* ignore */ }
      setMachines(enriched as any);
      // Günlük başlangıç/bitiş pencerelerini yükle
    } catch (error) {
      setError('Veriler yüklenirken bir hata oluştu. Lütfen daha sonra tekrar deneyin.');
      console.error('API çağrısı sırasında hata oluştu:', error);
    } finally {
      setLoading(false);
    }
  };


  // PLC durumlarını periyodik güncelle (her sekmede çalışsın - popup için)
  useEffect(() => {
    
    const interval = setInterval(async () => {
      try {
        const res = await fetch(apiUrl('/api/plc/machines'));
        if (res.ok) {
          const plc = await res.json();
          setMachines(prev => {
            const updated = prev.map(m => {
              const p = plc.find((x: any) => x.machineId === m.id);
              if (!p) return m;
              
              // Durum değişikliği algılaması
              // const wasRunning = m.isRunning;
              // const isNowRunning = p.isRunning;
              
              // Makine durduğunda popup aç - KALDIRILDI: Sadece WorkerInterface'te olmalı
              
              return { 
                ...m, 
                isRunning: p.isRunning, 
                isConnected: p.isConnected 
              } as any;
            });
            
            return updated;
          });
        }
      } catch (error) { 
        console.error('PLC fetch error:', error); // Debug log
      }
    }, 1000); // 1 saniyeye düşürdük - anlık güncelleme
    
    return () => clearInterval(interval);
  }, [activeTab]);

  // Gerçek zamanlı çalışma süresi hesaplama
  const calculateRealTimeWorkDuration = (employee: Employee) => {
    if (!employee.isActive || !employee.sessionStartTime) {
      return employee.totalWorkTime || '00:00:00';
    }
    
    const startTime = parseApiDate(employee.sessionStartTime).getTime();
    const now = new Date().getTime();
    const diff = now - startTime;
    
    const hours = Math.floor(diff / (1000 * 60 * 60));
    const minutes = Math.floor((diff % (1000 * 60 * 60)) / (1000 * 60));
    const seconds = Math.floor((diff % (1000 * 60)) / 1000);
    
    return `${hours.toString().padStart(2, '0')}:${minutes.toString().padStart(2, '0')}:${seconds.toString().padStart(2, '0')}`;
  };

  const handleEfficiencyFilterChange = (field: string, value: string) => {
    setEfficiencyFilters(prev => ({
      ...prev,
      [field]: value
    }));
  };

  const generateEfficiencyReport = () => {
    setShowEfficiencyData(true);
    setSuccess(`Verimlilik raporu oluşturuldu: ${efficiencyFilters.startDate} - ${efficiencyFilters.endDate} (${efficiencyFilters.analysisType === 'employee' ? 'Çalışan' : 'Makine'} bazlı)`);
  };

  const viewMachineEmployees = async (machineId: number, machineName: string) => {
    setSelectedMachineId(machineId);
    setSelectedMachineName(machineName);
    try {
      // Sadece aktif (EndTime null) oturumlar ve isim eşlemesi
      const [activeRes, employeesRes] = await Promise.all([
        fetch(apiUrl('/api/worksessions/active')),
        fetch(apiUrl('/api/employees'))
      ]);
      if (!activeRes.ok || !employeesRes.ok) { setMachineEmployees([]); return; }
      const [activeSessions, employeesAll] = await Promise.all([activeRes.json(), employeesRes.json()]);
      const onMachine = activeSessions.filter((s: any) => (s.machineId ?? s.MachineId) === machineId);
      const rows = onMachine.map((s: any) => {
        const emp = employeesAll.find((e: any) => e.id === (s.employeeId ?? s.EmployeeId));
        return { id: s.id ?? s.Id, employeeName: emp?.name ?? s.employee?.name ?? '-' };
      });
      setMachineEmployees(rows);
    } catch (error) {
      console.error('Error fetching machine employees:', error);
      setMachineEmployees([]);
    }
  };

  

  // Makine duruş popup fonksiyonları - KALDIRILDI: Sadece WorkerInterface'te olmalı
  const renderEmployeesTab = () => (
    <div className="admin-content-section">
      <h2>👥 Çalışan Durumları</h2>
      <p className="report-description">Çalışanların güncel durumlarını ve mesai bilgilerini gösterir</p>
      <div style={{ display: 'flex', justifyContent: 'flex-end', marginBottom: '1rem', gap: '1rem' }}>
        <label style={{ display: 'flex', alignItems: 'center', gap: '0.5rem' }}>
          <input type="checkbox" checked={showAllSessions} onChange={(e)=>setShowAllSessions(e.target.checked)} />
          Tüm Mesaidekiler + Sonlanan Mesailer
        </label>
      </div>
      
      <div className="table-container">
        <table className="data-table">
          <thead>
            <tr>
              <th>Çalışan</th>
              <th>Departman</th>
              <th>Kart No</th>
              <th>Mesaiye Giriş</th>
              <th>Durum</th>
              <th>Mevcut Makine</th>
              <th>Mevcut İstasyon</th>
              <th>Ürün Grubu</th>
              <th>İş Başlangıç</th>
              <th>Bitiş</th>
              <th>Toplam Çalışma Süresi</th>
              <th>Üretim Miktarı</th>
            </tr>
          </thead>
          <tbody>
            {/* Aktifler - Sadece çalışanlar veya tümü */}
            {employees
              .filter(employee => {
                const activeSession = workSessions.find((ws: any) => ws.employeeId === employee.id && !ws.endTime);
                return showAllSessions || activeSession; // Tümü seçiliyse hepsi, değilse sadece aktif çalışanlar
              })
              .map(employee => {
              const activeSession = workSessions.find((ws: any) => ws.employeeId === employee.id && !ws.endTime);

              // Makine veya istasyon adını belirle
              const currentMachine = activeSession?.machineName || machines?.find(m => m.id === activeSession?.machineId)?.name || '-';
              const currentStation = activeSession?.workType || '-';
              // Ürün grubu: Öncelik sırası: ProductionOrder.productName > productName > packagingType
              let productGroup = '-';
              if (activeSession?.productionOrder && activeSession.productionOrder.productName) {
                productGroup = activeSession.productionOrder.productName;
              } else if (activeSession?.productName) {
                productGroup = activeSession.productName;
              } else if (activeSession?.packagingType) {
                productGroup = activeSession.packagingType;
              }

              // Başlangıç ve bitiş zamanları
              const activeSessionStartRaw = activeSession
                ? (activeSession.startTime ?? (activeSession as any).StartTime)
                : undefined;
              const startTime = employee.sessionStartTime || activeSessionStartRaw;
              const endTime = activeSession?.endTime;

              const endedDurationMs = endedSessions
                .filter((s: any) => (s.employeeId ?? s.EmployeeId) === employee.id)
                .reduce((sum: number, session: any) => {
                  const sessionAny = session as any;
                  const stRaw = sessionAny.startTime ?? sessionAny.StartTime;
                  const enRaw = sessionAny.endTime ?? sessionAny.EndTime;
                  if (!stRaw || !enRaw) return sum;
                  const startMs = parseApiDate(stRaw).getTime();
                  if (startMs < todayStartTimestamp) return sum;
                  const endMs = parseApiDate(enRaw).getTime();
                  return sum + Math.max(0, endMs - startMs);
                }, 0);

              const activeDurationMs = activeSessionStartRaw && !endTime
                ? Math.max(0, Date.now() - parseApiDate(activeSessionStartRaw).getTime())
                : 0;

              const totalDurationMs = endedDurationMs + activeDurationMs;
              const workDuration = totalDurationMs > 0 ? formatDurationFromMs(totalDurationMs) : '-';

              return (
                <tr key={employee.id}>
                  <td><strong>{employee.name}</strong></td>
                  <td>{employee.position}</td>
                  <td>{employee.cardNumber}</td>
                  <td>{employee.clockInTime ? formatDateTimeTR(employee.clockInTime) : '-'}</td>
                  <td>
                    <span className={`status-badge ${activeSession ? 'active' : 'inactive'}`}>
                      {activeSession ? '🟢 Çalışıyor' : '⚪ Boşta'}
                    </span>
                  </td>
                  <td>{currentMachine}</td>
                  <td><span style={{fontWeight: 600}}>{currentStation}</span></td>
                  <td>{productGroup}</td>
                  <td>{startTime ? formatDateTimeTR(startTime) : '-'}</td>
                  <td>{endTime ? formatDateTimeTR(endTime) : (activeSession ? 'Devam ediyor' : '-')}</td>
                  <td><strong>{workDuration}</strong></td>
                  <td>{activeSession?.productionCount || '-'}</td>
                </tr>
              );
            })}

            {/* Sonlananlar (Tümü açıkken) */}
            {showAllSessions && endedSessions.map((s:any, idx:number) => {
              const currentMachine = s.machine?.name || s.machineName || '-';
              const currentStation = s.workType || '-';
              const productGroup = s.productName || s.packagingType || '-';
              const cells = [
                <td key="e"> <strong>{s.employee?.name || s.employeeName || '-'}</strong> </td>,
                <td key="d">{s.employee?.department || '-'}</td>,
                <td key="c">{s.employee?.cardNumber || '-'}</td>,
                <td key="ci">-</td>,
                <td key="st"><span className={`status-badge inactive`}>⚪ Pasif</span></td>,
                <td key="m">{currentMachine}</td>,
                <td key="w"><span style={{fontWeight: 600}}>{currentStation}</span></td>,
                <td key="p">{productGroup}</td>,
                <td key="s">{(s.startTime || s.StartTime) ? formatDateTimeTR(s.startTime ?? s.StartTime) : '-'}</td>,
                <td key="en">{(s.endTime || s.EndTime) ? formatDateTimeTR(s.endTime ?? s.EndTime) : '-'}</td>,
                <td key="du">{formatDurationHHMMSS(s.startTime ?? s.StartTime, s.endTime ?? s.EndTime)}</td>,
                <td key="pc">{typeof s.productionCount === 'number' ? s.productionCount : (s.productionCount ?? '-')}</td>
              ];
              return (<tr key={`ended-${s.id || idx}`}>{cells}</tr>);
            })}
          </tbody>
        </table>
      </div>
    </div>
  );

  const renderMachinesTab = () => (
    <div className="admin-content-section">
      <h2>🏭 Makine Durumları</h2>
       <p className="report-description">
        Tüm makinelerin anlık durumlarını ve üzerlerinde çalışan personeli gösterir
       </p>
      <div className="table-container">
        <table className="data-table">
          <thead>
            <tr>
              <th>Makine</th>
              <th>Kod</th>
              <th>Durum</th>
              <th>İşlemler</th>
            </tr>
          </thead>
          <tbody>
            {machines.map(machine => {
              // Schedule kontrolü doğrudan makine objesinden
              const now = new Date();
              let activeSchedule = false;
              if (machine.isPlannedToWork && machine.scheduleStartDate && machine.scheduleEndDate) {
                const start = new Date(machine.scheduleStartDate);
                const end = new Date(machine.scheduleEndDate);
                activeSchedule = now >= start && now <= end;
              }
              
              const today = new Date();
              const start = new Date(machine.scheduleStartDate);
              const end = new Date(machine.scheduleEndDate);
              const todayDate = new Date(today.getFullYear(), today.getMonth(), today.getDate());
              const startDate = new Date(start.getFullYear(), start.getMonth(), start.getDate());
              const endDate = new Date(end.getFullYear(), end.getMonth(), end.getDate() + 1); // Bitiş gününü de dahil et
              const isTodayInRange = todayDate >= startDate && todayDate < endDate;
                // Yeşil gösterim mantığı: plan aktif ve  vardiya true ise
              const showGreen = (machine.isPlannedToWork && activeSchedule && isTodayInRange) || machine.isRunning; // PLC'den gerçek zamanlı durum da ekle
              return (
                <tr key={machine.id}>
                  <td><strong>{machine.name}</strong></td>
                  <td><code>{(machine as any).code ?? (machine as any).Code ?? '-'}</code></td>
                  <td>
                    <span className="status-badge" style={{ backgroundColor: showGreen ? '#28a745' : '#dc3545' }}>
                      {showGreen ? '🟢 Çalışıyor' : '🔴 Durdu'}
                    </span>
                  </td>
                  <td>
                    <button 
                      className="btn btn-sm btn-primary"
                      onClick={() => viewMachineEmployees(machine.id, machine.name)}
                    >
                      👥 Çalışanları Görüntüle
                    </button>
                  </td>
                </tr>
              );
            })}
          </tbody>
        </table>
      </div>
    </div>
  );

  const [reportStart, setReportStart] = useState<string>(new Date().toISOString().slice(0,10));
  const [reportEnd, setReportEnd] = useState<string>(new Date().toISOString().slice(0,10));
  const [machineReport, setMachineReport] = useState<any[]>([]);
  const [employeeReport, setEmployeeReport] = useState<any[]>([]);
  const [activeShiftHours, setActiveShiftHours] = useState<number>(0);
  const [employeeChartEmployeeId, setEmployeeChartEmployeeId] = useState<string>('all');
  const [machineChartMachineId, setMachineChartMachineId] = useState<string>('all');
  const [machineChartShiftIds, setMachineChartShiftIds] = useState<number[]>([]);
  const [machineChartAssignedShifts, setMachineChartAssignedShifts] = useState<ShiftSummaryOption[]>([]);
  const [machineChartPlannedFilter, setMachineChartPlannedFilter] = useState<'include' | 'exclude'>('include');
  const [machineChartFaultFilter, setMachineChartFaultFilter] = useState<'include' | 'exclude'>('include');
  const [productionOrderChartData, setProductionOrderChartData] = useState<ProductionOrder[]>([]);
  const [machineChartEvents, setMachineChartEvents] = useState<any[]>([]);
  const [showDowntimeDrilldown, setShowDowntimeDrilldown] = useState(false);
  const [shiftStatus, setShiftStatus] = useState<{ shiftStart: number | null; shiftEnd: number | null }>({ shiftStart: null, shiftEnd: null });
  const [nowTick, setNowTick] = useState<number>(Date.now());

  const fetchReports = async () => {
    try {
      // Yerel gün başlangıcı/bitişi (UTC 'Z' eklemeden) gönder
      const startParam = reportStart.includes('T') ? reportStart : `${reportStart}T00:00:00`;
      const endParam = reportEnd.includes('T') ? reportEnd : `${reportEnd}T23:59:59`;
      const planned = machineChartPlannedFilter;
      const faults = machineChartFaultFilter;
      const [mRes, eRes, poRes, tsRes, psRes] = await Promise.all([
        fetch(apiUrl(`/reports/machines?start=${startParam}&end=${endParam}&planned=${planned}&faults=${faults}`)),
        fetch(apiUrl(`/reports/employees?start=${startParam}&end=${endParam}`)),
        fetch(apiUrl(`/productionorders?startDate=${reportStart}&endDate=${reportEnd}`)),
        fetch(apiUrl(`/tailoringstations?startDate=${reportStart}&endDate=${reportEnd}`)),
        fetch(apiUrl(`/packagingstations?startDate=${reportStart}&endDate=${reportEnd}`))
      ]);
      if (mRes.ok) {
        const machineData = await mRes.json();
        setMachineReport(machineData);
        // İlk makineyi otomatik seç (eğer henüz seçilmemişse)
        if (machineChartMachineId === 'all' && machineData.length > 0) {
          setMachineChartMachineId(String(machineData[0].machineId));
        }
      }
      if (eRes.ok) setEmployeeReport(await eRes.json());
      if (poRes.ok) setProductionOrderChartData(await poRes.json());
      if (tsRes.ok) setTailoringStations(await tsRes.json());
      if (psRes.ok) setPackagingStations(await psRes.json());
      setSuccess('Raporlar güncellendi');
    } catch (e) { setError('Raporlar alınamadı'); }
  };

  // Rapor sekmesine geçildiğinde ve alt menü değiştiğinde otomatik getir
  useEffect(() => {
    if (activeTab === 'reports' || activeTab === 'reportCharts') {
      fetchReports();
    }
  }, [activeTab, activeReportSubTab, machineChartPlannedFilter, machineChartFaultFilter]);

  useEffect(() => {
    const selectedMachineId = machineChartMachineId === 'all' ? null : Number(machineChartMachineId);
    const pick = selectedMachineId === null
      ? null
      : machineReport.find((x: any) => Number(x.machineId) === selectedMachineId);
    const sources = pick ? [pick] : machineReport;
    const availableIds = new Set(collectAvailableShiftSummaries(sources).map((s) => s.shiftId));
    const mergedIds = new Set([
      ...availableIds,
      ...machineChartAssignedShifts.map((s) => s.shiftId),
    ]);
    setMachineChartShiftIds((prev) => prev.filter((id) => mergedIds.has(id)));
  }, [machineChartMachineId, machineReport, machineChartAssignedShifts]);

  useEffect(() => {
    const loadAssignedShifts = async () => {
      if (machineChartMachineId === 'all') {
        setMachineChartAssignedShifts([]);
        return;
      }
      const machineId = Number(machineChartMachineId);
      if (Number.isNaN(machineId)) {
        setMachineChartAssignedShifts([]);
        return;
      }
      try {
        const res = await fetch(`${API_BASE_URL}/machineshiftassignments/machine/${machineId}`);
        if (!res.ok) {
          setMachineChartAssignedShifts([]);
          return;
        }
        const data = await res.json();
        const unique = new Map<number, ShiftSummaryOption>();
        (data || [])
          .filter((a: any) => a.isActive)
          .forEach((a: any) => {
            const id = Number(a.shiftId);
            if (Number.isNaN(id)) return;
            unique.set(id, {
              shiftId: id,
              shiftName: a.shiftName ?? `Vardiya ${id}`,
              avgEfficiencyPercent: 0,
            });
          });
        setMachineChartAssignedShifts(Array.from(unique.values()).sort((a, b) => a.shiftName.localeCompare(b.shiftName)));
      } catch {
        setMachineChartAssignedShifts([]);
      }
    };
    loadAssignedShifts();
  }, [machineChartMachineId, machineReport]);

  // Aktif vardiya saatlerini (tarih aralığına göre toplam) yükle
  useEffect(() => {
    const loadActiveShift = async () => {
      try {
        const res = await fetch(apiUrl('/api/shifts'));
        if (!res.ok) { setActiveShiftHours(0); return; }
        const shifts = await res.json();
        const active = (shifts || []).find((s: any) => s.isActive);
        if (!active) { setActiveShiftHours(0); return; }
        const toHours = (t: any) => {
          if (typeof t === 'string') { const [hh, mm] = t.split(':'); return (parseInt(hh||'0') + (parseInt(mm||'0')/60)); }
          const h = (t?.hour ?? 0); const m = (t?.minute ?? 0); return h + (m/60);
        };
        const daily = Math.max(0, toHours(active.endTime) - toHours(active.startTime));
        const sd = new Date(reportStart);
        const ed = new Date(reportEnd);
        const days = Math.max(1, Math.floor((Date.UTC(ed.getFullYear(), ed.getMonth(), ed.getDate()) - Date.UTC(sd.getFullYear(), sd.getMonth(), sd.getDate()))/(1000*60*60*24)) + 1);
        setActiveShiftHours(parseFloat((daily * days).toFixed(2)));
      } catch { setActiveShiftHours(0); }
    };
    if ((activeTab === 'reports' && activeReportSubTab === 'performance') || activeTab === 'reportCharts') {
      loadActiveShift();
    }
  }, [activeTab, activeReportSubTab, reportStart, reportEnd]);

  useEffect(() => {
    const loadShiftStatus = async () => {
      try {
        const res = await fetch(apiUrl('/api/dashboard/shift-status'));
        if (!res.ok) return;
        const data = await res.json();
        setShiftStatus({
          shiftStart: typeof data.shiftStart === 'number' ? data.shiftStart : Number(data.shiftStart),
          shiftEnd: typeof data.shiftEnd === 'number' ? data.shiftEnd : Number(data.shiftEnd)
        });
      } catch {
        // noop
      }
    };
    loadShiftStatus();
  }, []);

  useEffect(() => {
    const interval = window.setInterval(() => setNowTick(Date.now()), 1000);
    return () => window.clearInterval(interval);
  }, []);

  const renderReportsTab = () => (
    <div className="admin-content-section">

      {/* Makine bazlı raporun altında makine verimliliği raporu */}

      {activeReportSubTab === 'daily' && (
        <div className="report-content">
          <h3>🏭 Makine Verimliliği</h3>
          
          <div className="report-filters">
            <input type="date" className="form-input" value={reportStart} onChange={(e)=>setReportStart(e.target.value)} />
            <input type="date" className="form-input" value={reportEnd} onChange={(e)=>setReportEnd(e.target.value)} />
            <button className="btn btn-primary" onClick={fetchReports}>Rapor Oluştur</button>
          </div>

          {/* Ana Tablo - Makine Bazlı */}
          <div className="table-container">
            <table className="data-table">
              <thead>
                <tr>
                  <th>Makine</th>
                  <th>Geçen / Vardiya (dk)</th>
                  <th>Makine Başlatılmadı</th>
                  <th>Hedef Üretim</th>
                  <th>Gerçek Üretim</th>
                  <th>Net Çalışma (dk)</th>
                  <th>Toplam Duruş (dk)</th>
                  <th>Toplam Çalışan</th>
                  <th>Aktif Çalışan</th>
                  <th>Kapasite Kullanımı %</th>
                  <th>Verimlilik %</th>
                </tr>
              </thead>
              <tbody>
                {machineReport.map((r:any, idx:number) => {
                  const reportRangeEnd = new Date(reportEnd.includes('T') ? reportEnd : `${reportEnd}T23:59:59`);
                  const reportRangeStart = new Date(reportStart.includes('T') ? reportStart : `${reportStart}T00:00:00`);
                  const isOngoingReport = reportRangeEnd >= new Date(nowTick) && reportRangeStart <= new Date(nowTick);
                  const shiftHours = isOngoingReport
                    ? Number(r.elapsedShiftHours ?? r.ElapsedShiftHours ?? r.totalShiftHours ?? r.TotalShiftHours ?? 0)
                    : Number(r.totalShiftHours ?? r.TotalShiftHours ?? 0);
                  const capacityPercent = Number(r.capacityUtilizationPercent ?? (r.targetProduction > 0 ? (r.actualProduction / r.targetProduction) * 100 : 0));
                  const effectiveHours = Number(r.effectiveHours ?? r.EffectiveHours ?? 0);
                  const availableHours = Number(r.availableHours ?? r.AvailableHours ?? 0);
                  const breakdownHours = Number(r.breakdownHours ?? r.BreakdownHours ?? 0);
                  const makineBaslatilmadiHours = Number(r.makineBaslatilmadiHours ?? r.MakineBaslatilmadiHours ?? 0);
                  const totalDowntimeHours = breakdownHours + makineBaslatilmadiHours;
                  const efficiencyPercent = availableHours > 0 && effectiveHours > 0
                    ? (effectiveHours / availableHours) * 100
                    : Number(r.currentEfficiencyPercent ?? r.CurrentEfficiencyPercent ?? r.efficiencyPercent ?? r.EfficiencyPercent ?? 0);

                  const cells = [
                    <td key="n">{r.machineName}</td>,
                    <td key="sh">{shiftHours > 0 ? formatHoursAsMinutes(shiftHours) : '-'}</td>,
                    <td key="mb">{makineBaslatilmadiHours > 0 ? formatHoursAsMinutes(makineBaslatilmadiHours) : '-'}</td>,
                    <td key="tp">{r.targetProduction}</td>,
                    <td key="ap">{r.actualProduction}</td>,
                    <td key="op">{formatHoursAsMinutes(effectiveHours)}</td>,
                    <td key="bd">{formatHoursAsMinutes(totalDowntimeHours)}</td>,
                    <td key="de">{r.distinctEmployees}</td>,
                    <td key="ae">{r.activeEmployees || 0}</td>,
                    <td key="cap">{r.targetProduction > 0 ? `${capacityPercent.toFixed(1)}%` : '-'}</td>,
                    <td key="ef">{efficiencyPercent.toFixed(1)}%</td>
                  ];
                  return <tr key={idx}>{cells}</tr>;
                })}
              </tbody>
            </table>
          </div>

          {/* Grafikler "Rapor Grafikler" sekmesinde görülebilir */}
          
          {/* Alt Tablo - Çalışan Detayı */}
        </div>
      )}

      {/* Çalışan bazlı raporun altında çalışan verimliliği raporu */}
      {activeReportSubTab === 'performance' && (
        <div className="report-content">
          <h3>👥 Çalışan Verimliliği</h3>
          <div className="report-filters">
            <input type="date" className="form-input" value={reportStart} onChange={(e)=>setReportStart(e.target.value)} />
            <input type="date" className="form-input" value={reportEnd} onChange={(e)=>setReportEnd(e.target.value)} />
            <button className="btn btn-primary" onClick={fetchReports}>Raporu Getir</button>
            
          </div>

          <div className="table-container">
            <table className="data-table">
              <thead>
                <tr>
                  <th>Çalışan</th>
                  <th>Vardiya Süresi</th>
                  <th>Makine Başlatılmadı</th>
                  <th>Toplam Çalışma Süresi</th>
                  <th>Toplam Mola Süresi</th>
                  <th>Mola Sebebi</th>
                  <th>Etkin Süre</th>
                  <th>Üretim Adedi</th>
                  <th>Verimlilik %</th>
                </tr>
              </thead>
              <tbody>
                {employeeReport.map((r:any, idx:number) => {
                  const shiftHours = Number(r.totalShiftHours || 0);
                  const total = Number(r.totalWorkHours || 0);
                  const pb = Number(r.totalBreakHoursForDisplay ?? r.personalBreakHours ?? 0);
                  const effective = Number(r.effectiveHours || 0);
                  const fmtHM = (h:number) => { const hrs = Math.floor(h); const mins = Math.round((h - hrs) * 60); return hrs > 0 ? `${hrs} s ${mins} dk` : `${mins} dk`; };
                  const breakDetails = Array.isArray(r.breakReasonDetails) ? r.breakReasonDetails : [];
                  const breakText = breakDetails.length > 0
                    ? breakDetails.map((item:any) => {
                        const minutes = Math.round(Number(item.minutes) || 0);
                        const label = item.label || 'Mola';
                        return `${label}: ${minutes} dk`;
                      }).join(', ')
                    : (r.breakReasons || (pb > 0 ? `Kişisel/İhtiyaç: ${Math.round(pb * 60)} dk` : '-'));

                  // Verimlilik: Backend'de zaten doğru hesaplanıyor (üretim varsa ortalaması, yoksa süre verimliliği)
                  const efficiency = r.efficiencyPercent || 0;

                  return (
                    <tr key={idx}>
                      <td>{r.employeeName}</td>
                      <td>{shiftHours > 0 ? fmtHM(shiftHours) : '-'}</td>
                      <td>{r.makineBaslatilmadiHours ? fmtHM(r.makineBaslatilmadiHours) : '-'}</td>
                      <td>{fmtHM(total)}</td>
                      <td>{fmtHM(pb)}</td>
                      <td>{breakText}</td>
                      <td>{fmtHM(effective)}</td>
                      <td>{r.productionCount}</td>
                      <td>{Number(efficiency).toFixed(1)}%</td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>

          {/* Grafikler "Rapor Grafikler" sekmesinde görülebilir */}
        </div>
      )}
    </div>
  );

  // Üretim Emirlerini yükle
  const loadProductionOrders = async () => {
    try {
      const status = orderFilter === 'all' ? '' : orderFilter;
      const params = new URLSearchParams();
      if (status) params.append('status', status);
      if (orderStartDate) params.append('startDate', orderStartDate);
      if (orderEndDate) params.append('endDate', orderEndDate);
      const queryString = params.toString();
      const url = `${API_BASE_URL}/productionorders${queryString ? `?${queryString}` : ''}`;
      const response = await fetch(url);
      if (!response.ok) throw new Error('Üretim emirleri yüklenemedi');
      const data = await response.json();
      setProductionOrders(data);
    } catch (err: any) {
      setError(err.message);
    }
  };

  // Üretim Emri status güncelle
  const updateOrderStatus = async (orderId: number, newStatus: string) => {
    try {
      const response = await fetch(`${API_BASE_URL}/productionorders/${orderId}/status`, {
        method: 'PUT',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ status: newStatus })
      });

      if (!response.ok) {
        const errorData = await response.json();
        throw new Error(errorData.error || 'Status güncellenemedi');
      }

      setSuccess(`Üretim emri ${newStatus} olarak güncellendi`);
      loadProductionOrders();
    } catch (err: any) {
      setError(err.message);
    }
  };

  // Üretim Emri oluştur/güncelle
  const saveProductionOrder = async (formData: any) => {
    try {
      const url = editingOrder 
        ? `${API_BASE_URL}/productionorders/${editingOrder.id}`
        : `${API_BASE_URL}/productionorders`;
      
      const response = await fetch(url, {
        method: editingOrder ? 'PUT' : 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(formData)
      });

      if (!response.ok) {
        const errorData = await response.json();
        throw new Error(errorData.error || 'Üretim emri kaydedilemedi');
      }

      setSuccess(editingOrder ? 'Üretim emri güncellendi' : 'Üretim emri oluşturuldu');
      setShowOrderForm(false);
      setEditingOrder(null);
      loadProductionOrders();
    } catch (err: any) {
      setError(err.message);
    }
  };

  // Üretim Emri sil
  const deleteProductionOrder = async (id: number) => {
    if (!window.confirm('Bu üretim emrini silmek istediğinizden emin misiniz?')) return;
    
    try {
      const response = await fetch(`${API_BASE_URL}/productionorders/${id}`, {
        method: 'DELETE'
      });

      if (!response.ok) {
        const errorData = await response.json();
        throw new Error(errorData.error || 'Üretim emri silinemedi');
      }

      setSuccess('Üretim emri silindi');
      loadProductionOrders();
    } catch (err: any) {
      setError(err.message);
    }
  };

  // Emir detayını yükle
  const loadOrderDetail = async (orderId: number) => {
    try {
      const response = await fetch(`${API_BASE_URL}/productionorders/${orderId}`);
      if (!response.ok) throw new Error('Emir detayı yüklenemedi');
      const data = await response.json();
      setOrderDetail(data);
      setViewingOrderDetail(orderId);
    } catch (err: any) {
      setError(err.message);
    }
  };

  // YENİ: Terzilik istasyonu detay yükleme
  const loadTailoringDetail = async (stationId: number) => {
    try {
      const response = await fetch(`${API_BASE_URL}/tailoringstations/${stationId}`);
      if (!response.ok) throw new Error('İstasyon detayı yüklenemedi');
      const data = await response.json();
      setTailoringDetail(data);
    } catch (err: any) {
      console.error('❌ Terzilik detay hatası:', err);
      setError(err.message);
    }
  };

  // YENİ: Paketleme istasyonu detay yükleme
  const loadPackagingDetail = async (stationId: number) => {
    try {
      const response = await fetch(`${API_BASE_URL}/packagingstations/${stationId}`);
      if (!response.ok) throw new Error('İstasyon detayı yüklenemedi');
      const data = await response.json();
      setPackagingDetail(data);
    } catch (err: any) {
      console.error('❌ Paketleme detay hatası:', err);
      setError(err.message);
    }
  };

  // Terzilik İstasyonları API fonksiyonları
  const loadTailoringStations = async () => {
    try {
      const params = new URLSearchParams();
      if (tailoringStartDate) params.append('startDate', tailoringStartDate);
      if (tailoringEndDate) params.append('endDate', tailoringEndDate);
      const queryString = params.toString();
      const url = `${API_BASE_URL}/tailoringstations${queryString ? `?${queryString}` : ''}`;
      const response = await fetch(url);
      if (!response.ok) throw new Error('Terzilik istasyonları yüklenemedi');
      const data = await response.json();
      setTailoringStations(data);
    } catch (err: any) {
      setError(err.message);
    }
  };

  const saveTailoringStation = async (formData: any) => {
    try {
      // Tarihleri ISO formatına çevir
      const payload = {
        ...formData,
        startDate: new Date(formData.startDate).toISOString(),
        endDate: new Date(formData.endDate).toISOString()
      };

      const url = editingTailoring 
        ? `${API_BASE_URL}/tailoringstations/${editingTailoring.id}`
        : `${API_BASE_URL}/tailoringstations`;
      
      const response = await fetch(url, {
        method: editingTailoring ? 'PUT' : 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(payload)
      });

      if (!response.ok) throw new Error('Terzilik istasyonu kaydedilemedi');

      setSuccess(editingTailoring ? 'Terzilik istasyonu güncellendi' : 'Terzilik istasyonu oluşturuldu');
      setShowTailoringForm(false);
      setEditingTailoring(null);
      loadTailoringStations();
    } catch (err: any) {
      setError(err.message);
    }
  };

  const updateTailoringStatus = async (id: number, newStatus: string) => {
    try {
      const response = await fetch(`${API_BASE_URL}/tailoringstations/${id}/status` ,{
        method: 'PUT',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ Status: newStatus })
      });

      if (!response.ok) throw new Error('Durum güncellenemedi');

      setSuccess(`Terzilik istasyonu ${newStatus === 'InProgress' ? 'başlatıldı' : 'tamamlandı'}`);
      loadTailoringStations();
    } catch (err: any) {
      setError(err.message);
    }
  };

  const deleteTailoringStation = async (id: number) => {
    if (!window.confirm('Bu terzilik istasyonunu silmek istediğinizden emin misiniz?')) return;
    
    try {
      const response = await fetch(`${API_BASE_URL}/tailoringstations/${id}`, {
        method: 'DELETE'
      });

      if (!response.ok) throw new Error('Terzilik istasyonu silinemedi');

      setSuccess('Terzilik istasyonu silindi');
      loadTailoringStations();
    } catch (err: any) {
      setError(err.message);
    }
  };

  // Paketleme İstasyonları API fonksiyonları
  const loadPackagingStations = async () => {
    try {
      const params = new URLSearchParams();
      if (packagingStartDate) params.append('startDate', packagingStartDate);
      if (packagingEndDate) params.append('endDate', packagingEndDate);
      const queryString = params.toString();
      const url = `${API_BASE_URL}/packagingstations${queryString ? `?${queryString}` : ''}`;
      const response = await fetch(url);
      if (!response.ok) throw new Error('Paketleme istasyonları yüklenemedi');
      const data = await response.json();
      setPackagingStations(data);
    } catch (err: any) {
      setError(err.message);
    }
  };

  const savePackagingStation = async (formData: any) => {
    try {
      // Tarihleri ISO formatına çevir
      const payload = {
        ...formData,
        startDate: new Date(formData.startDate).toISOString(),
        endDate: new Date(formData.endDate).toISOString()
      };

      const url = editingPackaging 
        ? `${API_BASE_URL}/packagingstations/${editingPackaging.id}`
        : `${API_BASE_URL}/packagingstations`;
      
      const response = await fetch(url, {
        method: editingPackaging ? 'PUT' : 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(payload)
      });

      if (!response.ok) throw new Error('Paketleme istasyonu kaydedilemedi');

      setSuccess(editingPackaging ? 'Paketleme istasyonu güncellendi' : 'Paketleme istasyonu oluşturuldu');
      setShowPackagingForm(false);
      setEditingPackaging(null);
      loadPackagingStations();
    } catch (err: any) {
      setError(err.message);
    }
  };

  const updatePackagingStatus = async (id: number, newStatus: string) => {
    try {
      const response = await fetch(`${API_BASE_URL}/packagingstations/${id}/status`, {
        method: 'PUT',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ Status: newStatus })
      });

      if (!response.ok) throw new Error('Durum güncellenemedi');

      setSuccess(`Paketleme istasyonu ${newStatus === 'InProgress' ? 'başlatıldı' : 'tamamlandı'}`);
      loadPackagingStations();
    } catch (err: any) {
      setError(err.message);
    }
  };

  const deletePackagingStation = async (id: number) => {
    if (!window.confirm('Bu paketleme istasyonunu silmek istediğinizden emin misiniz?')) return;
    
    try {
      const response = await fetch(`${API_BASE_URL}/packagingstations/${id}`, {
        method: 'DELETE'
      });

      if (!response.ok) throw new Error('Paketleme istasyonu silinemedi');

      setSuccess('Paketleme istasyonu silindi');
      loadPackagingStations();
    } catch (err: any) {
      setError(err.message);
    }
  };

  // Makine CRUD fonksiyonları
  const saveMachine = async (formData: any) => {
    try {
      const url = editingMachine 
        ? `${API_BASE_URL}/machines/${editingMachine.id}`
        : `${API_BASE_URL}/machines`;

      // Sadece makineye ait alanları gönder
      const {
        scheduleStartDate,
        scheduleEndDate,
        isPlannedToWork,
        scheduleId,
        groupId,
        ...machinePayload
      } = formData;
      // plcRack ve plcSlot'u her zaman sayı olarak gönder
      // Alan adlarını backend ile birebir eşleştir
      const machinePayloadFixed: any = {
        Id: editingMachine ? editingMachine.id : undefined,
        Name: machinePayload.name,
        Code: machinePayload.code,
        Model: machinePayload.model,
        Description: machinePayload.description,
        PLCIpAddress: machinePayload.plcIpAddress,
        PLCRack: Number(machinePayload.plcRack),
        PLCSlot: Number(machinePayload.plcSlot),
        PLCRunBitAddress: machinePayload.plcRunBitAddress,
        IsActive: true,
        scheduleStartDate: scheduleStartDate || '',
        scheduleEndDate: scheduleEndDate || '',
        isPlannedToWork: typeof isPlannedToWork === 'boolean' ? isPlannedToWork : true,
        GroupId: groupId ?? null
      };
      // Opsiyonel PLC alanlarını sadece doluysa ekle
      if (machinePayload.plcFaultBitAddress) machinePayloadFixed.PLCFaultBitAddress = machinePayload.plcFaultBitAddress;
      if (machinePayload.plcSpeedWordAddress) machinePayloadFixed.PLCSpeedWordAddress = machinePayload.plcSpeedWordAddress;
      if (machinePayload.plcProductionDWordAddress) machinePayloadFixed.PLCProductionDWordAddress = machinePayload.plcProductionDWordAddress;
      if (machinePayload.plcMachineNameAddress) machinePayloadFixed.PLCMachineNameAddress = machinePayload.plcMachineNameAddress;
      // Debug: API'ye giden makine payload'ı
      console.log('Makine API payload:', machinePayloadFixed);
      const response = await fetch(url, {
        method: editingMachine ? 'PUT' : 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(machinePayloadFixed)
      });

      if (!response.ok) throw new Error('Makine kaydedilemedi');

      // Makine başarıyla kaydedildiyse, schedule alanları doluysa ayrı bir istek gönder
      let machineId = editingMachine ? editingMachine.id : null;
      if (!editingMachine) {
        // Yeni makine ise id'yi response'dan al
        const created = await response.json();
        machineId = created.id;
      }

      setSuccess(editingMachine ? 'Makine güncellendi' : 'Makine oluşturuldu');
      setShowMachineForm(false);
      setEditingMachine(null);
      loadDashboardData(); // Makineleri yeniden yükle
    } catch (err: any) {
      setError(err.message);
    }
  };

  const deleteMachine = async (id: number) => {
    if (!window.confirm('Bu makineyi silmek istediğinizden emin misiniz?')) return;
    
    try {
      const response = await fetch(`${API_BASE_URL}/machines/${id}`, {
        method: 'DELETE'
      });

      if (!response.ok) throw new Error('Makine silinemedi');

      setSuccess('Makine silindi');
      loadDashboardData();
    } catch (err: any) {
      setError(err.message);
    }
  };

  // Terzilik İstasyonları sekmesi render
  const renderTailoringStationsTab = () => {
    const filteredStations = tailoringStations.filter(station => {
      if (tailoringFilter === 'Planned') return station.status === 'Planned';
      if (tailoringFilter === 'InProgress') return station.status === 'InProgress';
      if (tailoringFilter === 'Completed') return station.status === 'Completed';
      return true;
    });

    return (
      <div>
        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '20px' }}>
          <h2>✂️ Terzilik İstasyonları</h2>
          <button className="btn-primary" onClick={() => { setShowTailoringForm(true); setEditingTailoring(null); }}>
            + Yeni İstasyon Oluştur
          </button>
        </div>

        {/* Filtre */}
        <div style={{ marginBottom: '20px', display: 'flex', flexWrap: 'wrap', gap: '10px', alignItems: 'center' }}>
          <div style={{ display: 'flex', gap: '8px', alignItems: 'center' }}>
            <button 
              className={tailoringFilter === 'Planned' ? 'filter-btn active' : 'filter-btn'}
              onClick={() => setTailoringFilter('Planned')}
            >
              📅 Planlanan
            </button>
            <button 
              className={tailoringFilter === 'InProgress' ? 'filter-btn active' : 'filter-btn'}
              onClick={() => setTailoringFilter('InProgress')}
            >
              ⚙️ Devam Eden
            </button>
            <button 
              className={tailoringFilter === 'Completed' ? 'filter-btn active' : 'filter-btn'}
              onClick={() => setTailoringFilter('Completed')}
            >
              ✅ Tamamlanan
            </button>
            <button 
              className={tailoringFilter === 'all' ? 'filter-btn active' : 'filter-btn'}
              onClick={() => setTailoringFilter('all')}
            >
              Tümü
            </button>
          </div>
          <div style={{ display: 'flex', gap: '8px', alignItems: 'center', marginLeft: 'auto' }}>
            <input 
              type="date" 
              className="form-input" 
              value={tailoringStartDate} 
              onChange={(e) => setTailoringStartDate(e.target.value)}
              style={{ width: '140px', padding: '6px 8px', fontSize: '13px' }}
              placeholder="Başlangıç Tarihi"
            />
            <span style={{ color: '#666' }}>-</span>
            <input 
              type="date" 
              className="form-input" 
              value={tailoringEndDate} 
              onChange={(e) => setTailoringEndDate(e.target.value)}
              style={{ width: '140px', padding: '6px 8px', fontSize: '13px' }}
              placeholder="Bitiş Tarihi"
            />
          </div>
        </div>

        {/* İstasyonlar Listesi */}
        <div className="orders-grid">
          {filteredStations.map(station => {
          const progressPercent = station.plannedQuantity > 0 
            ? ((station.currentQuantity || 0) / station.plannedQuantity) * 100 
            : 0;
          const utilizationPercent = station.plannedEmployeeCount > 0
            ? ((station.currentEmployees || 0) / station.plannedEmployeeCount) * 100
            : 0;
          
          return (
            <div key={station.id} className="order-card">
              <div className="order-header">
                <h3>{station.name}</h3>
                <span className={`status-badge ${
                  station.status === 'Planned' ? 'status-planned' : 
                  station.status === 'InProgress' ? 'status-inprogress' : 
                  'status-completed'
                }`}>
                  {station.status === 'Planned' ? '📅 Planlanan' : 
                   station.status === 'InProgress' ? '⚙️ Devam Ediyor' : 
                   '✅ Tamamlandı'}
                </span>
              </div>
              <div className="order-body">
                <p><strong>Ürün:</strong> {station.productName || '-'}</p>
                <p><strong>Planlanan Miktar:</strong> {station.plannedQuantity} adet</p>
                <p><strong>Gerçekleşen:</strong> {station.currentQuantity || 0} adet ({progressPercent.toFixed(1)}%)</p>
                <div className="progress-bar">
                  <div className="progress-fill" style={{ width: `${Math.min(progressPercent, 100)}%` }}></div>
                </div>
                <p><strong>Günlük Hedef:</strong> {station.dailyTargetQuantity} adet</p>
                <p><strong>Personel Kullanımı:</strong> {station.currentEmployees || 0} / {station.plannedEmployeeCount} ({utilizationPercent.toFixed(0)}%)</p>
                <p><strong>Tarih Aralığı:</strong> {new Date(station.startDate).toLocaleDateString()} - {new Date(station.endDate).toLocaleDateString()}</p>
              </div>
              <div className="order-footer" style={{ display: 'flex', gap: '6px', flexWrap: 'wrap' }}>
                <button className="btn-primary" onClick={() => loadTailoringDetail(station.id)} style={{ fontSize: '11px', padding: '5px 8px', whiteSpace: 'nowrap' }}>
                  📊 Detay
                </button>
                <button className="btn-secondary" onClick={() => { setEditingTailoring(station); setShowTailoringForm(true); }} style={{ fontSize: '11px', padding: '5px 8px', whiteSpace: 'nowrap' }}>
                  ✏️ Düzenle
                </button>
                {station.status === 'Planned' && (
                  <button className="btn-success" onClick={() => updateTailoringStatus(station.id, 'InProgress')} style={{ fontSize: '11px', padding: '5px 8px', whiteSpace: 'nowrap' }}>
                    ▶️ Başlat
                  </button>
                )}
                {station.status === 'InProgress' && (
                  <button className="btn-warning" onClick={() => updateTailoringStatus(station.id, 'Completed')} style={{ fontSize: '11px', padding: '5px 8px', whiteSpace: 'nowrap' }}>
                    ✅ Tamamla
                  </button>
                )}
                <button className="btn-danger" onClick={() => deleteTailoringStation(station.id)} style={{ fontSize: '11px', padding: '5px 8px', whiteSpace: 'nowrap' }}>
                  🗑️ Sil
                </button>
              </div>
            </div>
          );
        })}
      </div>

        {filteredStations.length === 0 && (
          <div className="empty-state">
            <p>Henüz terzilik istasyonu bulunmuyor.</p>
          </div>
        )}

        {showTailoringForm && (
          <TailoringStationForm
            station={editingTailoring}
            onSave={saveTailoringStation}
            onCancel={() => { setShowTailoringForm(false); setEditingTailoring(null); }}
          />
        )}
      </div>
    );
  };

  // Paketleme İstasyonları sekmesi render
  const renderPackagingStationsTab = () => {
    const filteredStations = packagingStations.filter(station => {
      if (packagingFilter === 'Planned') return station.status === 'Planned';
      if (packagingFilter === 'InProgress') return station.status === 'InProgress';
      if (packagingFilter === 'Completed') return station.status === 'Completed';
      return true;
    });

    return (
      <div>
        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '20px' }}>
          <h2>📦 Paketleme İstasyonları</h2>
          <button className="btn-primary" onClick={() => { setShowPackagingForm(true); setEditingPackaging(null); }}>
            + Yeni İstasyon Oluştur
          </button>
        </div>

        {/* Filtre */}
        <div style={{ marginBottom: '20px', display: 'flex', flexWrap: 'wrap', gap: '10px', alignItems: 'center' }}>
          <div style={{ display: 'flex', gap: '8px', alignItems: 'center' }}>
            <button 
              className={packagingFilter === 'all' ? 'filter-btn active' : 'filter-btn'}
              onClick={() => setPackagingFilter('all')}
            >
              Tümü
            </button>
            <button 
              className={packagingFilter === 'Planned' ? 'filter-btn active' : 'filter-btn'}
              onClick={() => setPackagingFilter('Planned')}
            >
              📅 Planlanan
            </button>
            <button 
              className={packagingFilter === 'InProgress' ? 'filter-btn active' : 'filter-btn'}
              onClick={() => setPackagingFilter('InProgress')}
            >
              ⚙️ Devam Eden
            </button>
            <button 
              className={packagingFilter === 'Completed' ? 'filter-btn active' : 'filter-btn'}
              onClick={() => setPackagingFilter('Completed')}
            >
              ✅ Tamamlanan
            </button>
          </div>
          <div style={{ display: 'flex', gap: '8px', alignItems: 'center', marginLeft: 'auto' }}>
            <input 
              type="date" 
              className="form-input" 
              value={packagingStartDate} 
              onChange={(e) => setPackagingStartDate(e.target.value)}
              style={{ width: '140px', padding: '6px 8px', fontSize: '13px' }}
              placeholder="Başlangıç Tarihi"
            />
            <span style={{ color: '#666' }}>-</span>
            <input 
              type="date" 
              className="form-input" 
              value={packagingEndDate} 
              onChange={(e) => setPackagingEndDate(e.target.value)}
              style={{ width: '140px', padding: '6px 8px', fontSize: '13px' }}
              placeholder="Bitiş Tarihi"
            />
          </div>
        </div>

        {/* İstasyonlar Listesi */}
        <div className="orders-grid">
          {filteredStations.map(station => {
          const progressPercent = station.plannedQuantity > 0 
            ? ((station.currentQuantity || 0) / station.plannedQuantity) * 100 
            : 0;
          const utilizationPercent = station.plannedEmployeeCount > 0
            ? ((station.currentEmployees || 0) / station.plannedEmployeeCount) * 100
            : 0;
          
          return (
            <div key={station.id} className="order-card">
              <div className="order-header">
                <h3>{station.name}</h3>
                <span className={`status-badge ${
                  station.status === 'Planned' ? 'status-planned' : 
                  station.status === 'InProgress' ? 'status-inprogress' : 
                  'status-completed'
                }`}>
                  {station.status === 'Planned' ? '📅 Planlanan' : 
                   station.status === 'InProgress' ? '⚙️ Devam Ediyor' : 
                   '✅ Tamamlandı'}
                </span>
              </div>
              <div className="order-body">
                <p><strong>Ürün:</strong> {station.productName}</p>
                <p><strong>Paketleme Türü:</strong> {station.availablePackagingTypes || '-'}</p>
                <p><strong>Planlanan Miktar:</strong> {station.plannedQuantity} adet</p>
                <p><strong>Gerçekleşen:</strong> {station.currentQuantity || 0} adet ({progressPercent.toFixed(1)}%)</p>
                <div className="progress-bar">
                  <div className="progress-fill" style={{ width: `${Math.min(progressPercent, 100)}%` }}></div>
                </div>
                <p><strong>Günlük Hedef:</strong> {station.dailyTargetQuantity || '-'} adet</p>
                <p><strong>Personel Kullanımı:</strong> {station.currentEmployees || 0} / {station.plannedEmployeeCount} ({utilizationPercent.toFixed(0)}%)</p>
                <p><strong>Tarih Aralığı:</strong> {new Date(station.startDate).toLocaleDateString()} - {station.endDate ? new Date(station.endDate).toLocaleDateString() : '-'}</p>
              </div>
              <div className="order-footer" style={{ display: 'flex', gap: '6px', flexWrap: 'wrap' }}>
                <button className="btn-primary" onClick={() => loadPackagingDetail(station.id)} style={{ fontSize: '11px', padding: '5px 8px', whiteSpace: 'nowrap' }}>
                  📊 Detay
                </button>
                <button className="btn-secondary" onClick={() => { setEditingPackaging(station); setShowPackagingForm(true); }} style={{ fontSize: '11px', padding: '5px 8px', whiteSpace: 'nowrap' }}>
                  ✏️ Düzenle
                </button>
                {station.status === 'Planned' && (
                  <button className="btn-success" onClick={() => updatePackagingStatus(station.id, 'InProgress')} style={{ fontSize: '11px', padding: '5px 8px', whiteSpace: 'nowrap' }}>
                    ▶️ Başlat
                  </button>
                )}
                {station.status === 'InProgress' && (
                  <button className="btn-warning" onClick={() => updatePackagingStatus(station.id, 'Completed')} style={{ fontSize: '11px', padding: '5px 8px', whiteSpace: 'nowrap' }}>
                    ✅ Tamamla
                  </button>
                )}
                <button className="btn-danger" onClick={() => deletePackagingStation(station.id)} style={{ fontSize: '11px', padding: '5px 8px', whiteSpace: 'nowrap' }}>
                  🗑️ Sil
                </button>
              </div>
            </div>
          );
        })}
      </div>

        {filteredStations.length === 0 && (
          <div className="empty-state">
            <p>Henüz paketleme istasyonu bulunmuyor.</p>
          </div>
        )}

        {showPackagingForm && (
          <PackagingStationForm
            station={editingPackaging}
            onSave={savePackagingStation}
            onCancel={() => { setShowPackagingForm(false); setEditingPackaging(null); }}
          />
        )}
      </div>
    );
  };

  // Üretim Emirleri sekmesi render
  const renderProductionOrdersTab = () => (
    <div>
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '20px' }}>
        <h2>📋 Üretim Emirleri</h2>
        <button className="btn-primary" onClick={() => { setShowOrderForm(true); setEditingOrder(null); }}>
          + Yeni Emir Oluştur
        </button>
      </div>

      {/* Filtre */}
      <div style={{ marginBottom: '20px', display: 'flex', flexWrap: 'wrap', gap: '10px', alignItems: 'center' }}>
        <div style={{ display: 'flex', gap: '8px', alignItems: 'center' }}>
          <button 
            className={orderFilter === 'all' ? 'filter-btn active' : 'filter-btn'}
            onClick={() => setOrderFilter('all')}
          >
            Tümü
          </button>
          <button 
            className={orderFilter === 'Planned' ? 'filter-btn active' : 'filter-btn'}
            onClick={() => setOrderFilter('Planned')}
          >
            📅 Planlanan
          </button>
          <button 
            className={orderFilter === 'InProgress' ? 'filter-btn active' : 'filter-btn'}
            onClick={() => setOrderFilter('InProgress')}
          >
            ⚙️ Devam Eden
          </button>
          <button 
            className={orderFilter === 'Completed' ? 'filter-btn active' : 'filter-btn'}
            onClick={() => setOrderFilter('Completed')}
          >
            ✅ Tamamlanan
          </button>
        </div>
        <div style={{ display: 'flex', gap: '8px', alignItems: 'center', marginLeft: 'auto' }}>
          <input 
            type="date" 
            className="form-input" 
            value={orderStartDate} 
            onChange={(e) => setOrderStartDate(e.target.value)}
            style={{ width: '140px', padding: '6px 8px', fontSize: '13px' }}
            placeholder="Başlangıç Tarihi"
          />
          <span style={{ color: '#666' }}>-</span>
          <input 
            type="date" 
            className="form-input" 
            value={orderEndDate} 
            onChange={(e) => setOrderEndDate(e.target.value)}
            style={{ width: '140px', padding: '6px 8px', fontSize: '13px' }}
            placeholder="Bitiş Tarihi"
          />
        </div>
      </div>

      {/* Emir Formu Modal */}
      {showOrderForm && (
        <ProductionOrderForm
          order={editingOrder}
          machines={machines}
          onSave={saveProductionOrder}
          onCancel={() => { setShowOrderForm(false); setEditingOrder(null); }}
        />
      )}

      {/* Emirler Listesi */}
      <div className="orders-grid">
        {productionOrders.map(order => {
          const personnelUsagePercent = order.plannedEmployeeCount > 0
            ? ((order.currentEmployees || 0) / order.plannedEmployeeCount) * 100
            : 0;

          return (
          <div key={order.id} className="order-card">
            <div className="order-header">
              <h3>{order.orderCode}</h3>
              <span className={`status-badge status-${order.status.toLowerCase()}`}>
                {order.status === 'Planned' && '📅 Planlanan'}
                {order.status === 'InProgress' && '⚙️ Devam Eden'}
                {order.status === 'Completed' && '✅ Tamamlandı'}
              </span>
            </div>
            <div className="order-body">
              <p><strong>Ürün:</strong> {order.productName}</p>
              <p><strong>Makine:</strong> {order.machineName}</p>
              <p><strong>Planlanan:</strong> {order.plannedQuantity} adet</p>
              <p><strong>Gerçekleşen:</strong> {order.actualQuantity} adet ({order.progress.toFixed(1)}%)</p>
              <div className="progress-bar">
                <div className="progress-fill" style={{ width: `${Math.min(order.progress, 100)}%` }}></div>
              </div>
              <p><strong>Günlük Hedef:</strong> {order.dailyTargetQuantity} adet</p>
              <p><strong>Personel Kullanımı:</strong> {order.currentEmployees || 0} / {order.plannedEmployeeCount} ({personnelUsagePercent.toFixed(0)}%)</p>
              <p><strong>Tarih Aralığı:</strong> {new Date(order.startDate).toLocaleDateString()} - {new Date(order.endDate).toLocaleDateString()}</p>
              {order.notes && <p className="order-notes">{order.notes}</p>}
            </div>
            <div className="order-footer" style={{ display: 'flex', gap: '6px', flexWrap: 'wrap' }}>
              <button className="btn-primary" onClick={() => loadOrderDetail(order.id)} style={{ fontSize: '11px', padding: '5px 8px', whiteSpace: 'nowrap' }}>
                📊 Detay
              </button>
              <button className="btn-secondary" onClick={() => { setEditingOrder(order); setShowOrderForm(true); }} style={{ fontSize: '11px', padding: '5px 8px', whiteSpace: 'nowrap' }}>
                ✏️ Düzenle
              </button>
              {order.status === 'Planned' && (
                <button className="btn-success" onClick={() => updateOrderStatus(order.id, 'InProgress')} style={{ fontSize: '11px', padding: '5px 8px', whiteSpace: 'nowrap' }}>
                  ▶️ Başlat
                </button>
              )}
              {order.status === 'InProgress' && (
                <button className="btn-warning" onClick={() => updateOrderStatus(order.id, 'Completed')} style={{ fontSize: '11px', padding: '5px 8px', whiteSpace: 'nowrap' }}>
                  ✅ Tamamla
                </button>
              )}
              <button className="btn-danger" onClick={() => deleteProductionOrder(order.id)} style={{ fontSize: '11px', padding: '5px 8px', whiteSpace: 'nowrap' }}>
                🗑️ Sil
              </button>
            </div>
          </div>
        );
        })}
      </div>

      {productionOrders.length === 0 && (
        <div className="empty-state">
          <p>Henüz üretim emri bulunmuyor.</p>
        </div>
      )}

      {/* Emir Detay Modal */}
      {viewingOrderDetail && orderDetail && (
        <div className="modal-overlay" onClick={() => { setViewingOrderDetail(null); setOrderDetail(null); }}>
          <div className="modal-content order-detail-modal" onClick={(e) => e.stopPropagation()}>
            <div className="modal-header">
              <h2>📋 {orderDetail.orderCode} - Detay</h2>
              <button className="close-btn" onClick={() => { setViewingOrderDetail(null); setOrderDetail(null); }}>×</button>
            </div>
            
            <div className="order-detail-body">
              <div className="detail-section">
                <h3>📦 Genel Bilgiler</h3>
                <div className="detail-grid">
                  <div className="detail-item">
                    <span className="detail-label">Ürün:</span>
                    <span className="detail-value">{orderDetail.productName}</span>
                  </div>
                  <div className="detail-item">
                    <span className="detail-label">Makine:</span>
                    <span className="detail-value">{orderDetail.machineName}</span>
                  </div>
                  <div className="detail-item">
                    <span className="detail-label">Durum:</span>
                    <span className={`status-badge status-${orderDetail.status.toLowerCase()}`}>
                      {orderDetail.status === 'Planned' && '📅 Planlanan'}
                      {orderDetail.status === 'InProgress' && '⚙️ Devam Eden'}
                      {orderDetail.status === 'Completed' && '✅ Tamamlandı'}
                    </span>
                  </div>
                  <div className="detail-item">
                    <span className="detail-label">Oluşturan:</span>
                    <span className="detail-value">{orderDetail.createdBy || '-'}</span>
                  </div>
                  <div className="detail-item">
                    <span className="detail-label">Planlanan Personel:</span>
                    <span className="detail-value">{orderDetail.plannedEmployeeCount}</span>
                  </div>
                  <div className="detail-item">
                    <span className="detail-label">Güncel Personel:</span>
                    <span className="detail-value">{orderDetail.currentEmployees || 0}</span>
                  </div>
                </div>
              </div>

              <div className="detail-section">
                <h3>🎯 Planlanan vs Gerçekleşen</h3>
                <div className="metrics-grid">
                  <div className="metric-card">
                    <div className="metric-label">Planlanan Miktar</div>
                    <div className="metric-value">{orderDetail.plannedQuantity || 0} adet</div>
                  </div>
                  <div className="metric-card">
                    <div className="metric-label">Gerçekleşen</div>
                    <div className="metric-value">{orderDetail.actualQuantity || 0} adet</div>
                  </div>
                  <div className="metric-card">
                    <div className="metric-label">İlerleme</div>
                    <div className="metric-value">{orderDetail.progress.toFixed(1)}%</div>
                    <div className="progress-bar">
                      <div className="progress-fill" style={{ width: `${Math.min(orderDetail.progress, 100)}%` }}></div>
                    </div>
                  </div>
                  <div className="metric-card">
                    <div className="metric-label">Personel Kullanımı</div>
                    <div className="metric-value">
                      {(orderDetail.currentEmployees || 0)} / {orderDetail.plannedEmployeeCount}{' '}
                      ({orderDetail.plannedEmployeeCount > 0 ? (((orderDetail.currentEmployees || 0) / orderDetail.plannedEmployeeCount) * 100).toFixed(0) : 0}%)
                    </div>
                  </div>
                </div>
              </div>

              <div className="detail-section">
                <h3>📅 Zaman Bilgileri</h3>
                <div className="detail-grid">
                  <div className="detail-item">
                    <span className="detail-label">Planlanan Başlangıç:</span>
                    <span className="detail-value">{new Date(orderDetail.startDate).toLocaleString('tr-TR')}</span>
                  </div>
                  <div className="detail-item">
                    <span className="detail-label">Planlanan Bitiş:</span>
                    <span className="detail-value">{new Date(orderDetail.endDate).toLocaleString('tr-TR')}</span>
                  </div>
                  <div className="detail-item">
                    <span className="detail-label">Gerçek Başlangıç:</span>
                    <span className="detail-value">
                      {orderDetail.actualStartDate ? new Date(orderDetail.actualStartDate).toLocaleString('tr-TR') : 'Henüz başlamadı'}
                    </span>
                  </div>
                  <div className="detail-item">
                    <span className="detail-label">Gerçek Bitiş:</span>
                    <span className="detail-value">
                      {orderDetail.actualEndDate ? new Date(orderDetail.actualEndDate).toLocaleString('tr-TR') : 'Devam ediyor'}
                    </span>
                  </div>
                </div>

                <div className="metrics-grid" style={{ marginTop: '1rem' }}>
                  <div className="metric-card">
                    <div className="metric-label">İş Günü Sayısı</div>
                    <div className="metric-value">{Math.ceil((new Date(orderDetail.endDate).getTime() - new Date(orderDetail.startDate).getTime()) / (1000 * 60 * 60 * 24)) + 1} gün</div>
                  </div>
                  <div className="metric-card">
                    <div className="metric-label">Günlük Hedef</div>
                    <div className="metric-value">{orderDetail.dailyTargetQuantity} adet/gün</div>
                  </div>
                  <div className="metric-card">
                    <div className="metric-label">Toplam Çalışma</div>
                    <div className="metric-value">{orderDetail.totalWorkHours.toFixed(1)} saat</div>
                  </div>
                </div>
              </div>

              <div className="detail-section">
                <h3>👥 Çalışan Seansları ({orderDetail.workSessions?.length || 0})</h3>
                {orderDetail.workSessions && orderDetail.workSessions.length > 0 ? (
                  <table className="data-table">
                    <thead>
                      <tr>
                        <th>Çalışan</th>
                        <th>Başlangıç</th>
                        <th>Bitiş</th>
                        <th>Üretim</th>
                      </tr>
                    </thead>
                    <tbody>
                      {orderDetail.workSessions.map((session: any) => (
                        <tr key={session.id}>
                          <td>{session.employeeName}</td>
                          <td>{new Date(session.startTime).toLocaleString('tr-TR')}</td>
                          <td>{session.endTime ? new Date(session.endTime).toLocaleString('tr-TR') : 'Devam ediyor'}</td>
                          <td>{session.productionCount} adet</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                ) : (
                  <p style={{ color: '#999', fontStyle: 'italic' }}>Henüz çalışma seansı yok</p>
                )}
              </div>

              {orderDetail.notes && (
                <div className="detail-section">
                  <h3>📝 Notlar</h3>
                  <p className="order-notes">{orderDetail.notes}</p>
                </div>
              )}
            </div>
          </div>
        </div>
      )}
    </div>
  );

  // Üretim Emirleri sekmesi sonu

 

  const renderManagementTab = () => (
    <div className="admin-content-section">
      <h2>🛠️ Yönetim</h2>
      <br></br>
      {managementSubTab === 'machine' && (
        <div>
          <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '20px' }}>
            <div>
              <h3>🏭 Makine Yönetimi</h3>
              <p style={{color: '#666', marginTop: '5px'}}></p>
            </div>
            <button className="btn-primary" onClick={() => { setShowMachineForm(true); setEditingMachine(null); }}>
              + Yeni Makine Ekle
            </button>
          </div>
           <br />
          <div className="table-container">
            <table className="data-table">
              <thead>
                <tr>
                  <th>Makine Adı</th>
                  <th>Kod</th>
                  <th>Model</th>
                  <th>PLC IP</th>
                  <th>PLC Run Bit</th>
                  <th>PLC Fault Bit</th>
                  <th>İşlemler</th>
                </tr>
              </thead>
              <tbody>
                {machines.map(machine => (
                  <tr key={machine.id}>
                    <td><strong>{machine.name}</strong></td>
                    <td><code>{machine.code}</code></td>
                    <td>{(machine as any).model || '-'}</td>
                    <td><code>{(machine as any).plcIpAddress || '-'}</code></td>
                    <td><code>{(machine as any).plcRunBitAddress || '-'}</code></td>
                    <td><code>{(machine as any).plcFaultBitAddress || '-'}</code></td>
                    <td>
                      <button 
                        className="btn btn-sm btn-secondary"
                        onClick={() => openMachineShiftModal(machine)}
                        style={{ marginRight: '4px', padding: '4px 8px', fontSize: '0.78rem', lineHeight: 1.1, borderRadius: '6px' }}
                      >
                        📅 Vardiya Atama
                      </button>
                      <button 
                        className="btn btn-sm btn-secondary"
                        onClick={() => openMachineBreakPolicyModal(machine)}
                        style={{ marginRight: '4px', padding: '4px 8px', fontSize: '0.78rem', lineHeight: 1.1, borderRadius: '6px' }}
                      >
                        🕒 Mola Politikası
                      </button>
                      <button 
                        className="btn btn-sm btn-primary"
                        onClick={() => {
                          setEditingMachine({
                            ...machine,
                            scheduleStartDate: machine.scheduleStartDate ? machine.scheduleStartDate.slice(0,10) : '',
                            scheduleEndDate: machine.scheduleEndDate ? machine.scheduleEndDate.slice(0,10) : '',
                            isPlannedToWork: machine.isPlannedToWork ?? true
                          });
                          setShowMachineForm(true);
                        }}
                        style={{ marginRight: '4px', padding: '4px 8px', fontSize: '0.78rem', lineHeight: 1.1, borderRadius: '6px' }}
                      >
                        ✏️ Düzenle
                      </button>
                      <button 
                        className="btn btn-sm btn-danger"
                        onClick={() => deleteMachine(machine.id)}
                        style={{ marginTop:'4px', padding: '4px 10px', fontSize: '0.78rem', lineHeight: 1.1, borderRadius: '6px' }}
                      >
                        🗑️ Sil
                      </button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          {showMachineForm && (
            <MachineForm
              machine={editingMachine}
              onSave={saveMachine}
              onCancel={() => { setShowMachineForm(false); setEditingMachine(null); }}
              groups={groups}
            />
          )}
          {showMachineBreakPolicyModal && selectedMachineBreakPolicyMachine && (
            <div className="modal-overlay" onClick={() => { setShowMachineBreakPolicyModal(false); setSelectedMachineBreakPolicyMachine(null); }}>
              <div className="modal-content" style={{ maxWidth: '980px' }} onClick={(e) => e.stopPropagation()}>
                <h3>🕒 {selectedMachineBreakPolicyMachine.name} - Mola Politikası</h3>
                <p style={{ marginTop: '0.5rem', color: '#666' }}>
                  Bu makineye atanmış vardiyaların molaları listelenir. Vardiya seçimi burada yapılmaz; vardiyalar &quot;Vardiya Atama&quot; ekranından yönetilir.
                </p>

                <div style={{ marginTop: '0.75rem', padding: '0.85rem 1rem', borderRadius: '8px', background: '#f0fdf4', border: '1px solid #bbf7d0', color: '#14532d', fontSize: '0.92rem', lineHeight: 1.5 }}>
                  <strong>Verimlilik formülü:</strong> Çalışma Süresi ÷ Kullanılabilir Süre × 100<br />
                  <span style={{ color: '#166534' }}>
                    Kullanılabilir süre = vardiya süresi − planlı çalışılmayan molalar · Çalışma süresi = brüt çalışma − plansız duruşlar
                  </span>
                </div>

                <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '12px', marginTop: '1rem' }}>
                  <div style={{ border: '1px solid #86efac', borderRadius: '8px', padding: '12px', background: '#f0fdf4' }}>
                    <div style={{ fontWeight: 700, marginBottom: '4px', color: '#166534' }}>Mola dahil çalışma</div>
                    <div style={{ color: '#555', fontSize: '0.92rem' }}>
                      Mola süresi kullanılabilir süreye dahildir. Makine molada çalışırsa çalışma süresine eklenir; çalışmazsa cezalandırılmaz.
                    </div>
                  </div>
                  <div style={{ border: '1px solid #fdba74', borderRadius: '8px', padding: '12px', background: '#fff7ed' }}>
                    <div style={{ fontWeight: 700, marginBottom: '4px', color: '#c2410c' }}>Mola dahil değil</div>
                    <div style={{ color: '#555', fontSize: '0.92rem' }}>
                      Planlı çalışılmayan süre olarak kabul edilir; yalnızca kullanılabilir süreden düşülür. Molada çalışılmadığı için ek ceza uygulanmaz.
                    </div>
                  </div>
                </div>

                {machineBreakPolicyShiftGaps.length > 0 && (
                  <div style={{ marginTop: '0.75rem', padding: '0.75rem 1rem', borderRadius: '8px', background: '#fffbeb', border: '1px solid #fcd34d', color: '#92400e', fontSize: '0.9rem' }}>
                    <strong>Mola tanımlı olmayan aktif vardiyalar:</strong>{' '}
                    {machineBreakPolicyShiftGaps.map((g) => g.shiftName).join(', ')}.
                    {' '}Bu vardiyalar için molaları <em>Yönetim → Vardiya/Mola</em> ekranından tanımlayın.
                  </div>
                )}

                <div className="table-container" style={{ maxHeight: '55vh', overflowY: 'auto', marginTop: '1rem' }}>
                  <table className="data-table">
                    <thead>
                      <tr>
                        <th>Vardiya</th>
                        <th>Mola</th>
                        <th>Saat</th>
                        <th>Durum</th>
                        <th>Mola Politikası</th>
                      </tr>
                    </thead>
                    <tbody>
                      {machineBreakPolicyRows.length > 0 ? machineBreakPolicyRows.map(row => (
                        <tr key={row.shiftBreakId}>
                          <td>{row.shiftName}</td>
                          <td><strong>{row.breakName}</strong></td>
                          <td>{row.startTime.substring(0, 5)} - {row.endTime.substring(0, 5)}</td>
                          <td style={{ textAlign: 'center' }}>
                            <select
                              className="form-input"
                              value={row.isActive ? 'active' : 'passive'}
                              onChange={(e) => setMachineBreakPolicyRows(prev => prev.map(item => (
                                item.shiftBreakId === row.shiftBreakId
                                  ? { ...item, isActive: e.target.value === 'active' }
                                  : item
                              )))}
                              style={{ minWidth: '110px', fontSize: '0.9rem' }}
                            >
                              <option value="active">Aktif</option>
                              <option value="passive">Pasif</option>
                            </select>
                          </td>
                          <td style={{ textAlign: 'center' }}>
                            <select
                              className="form-input"
                              value={row.includeInDenominator ? 'works' : 'planned'}
                              disabled={!row.isActive}
                              onChange={(e) => setMachineBreakPolicyRows(prev => prev.map(item => (
                                item.shiftBreakId === row.shiftBreakId
                                  ? { ...item, includeInDenominator: e.target.value === 'works' }
                                  : item
                              )))}
                              style={{ minWidth: '200px', fontSize: '0.9rem' }}
                            >
                              <option value="works">Mola dahil çalışma</option>
                              <option value="planned">Mola dahil değil</option>
                            </select>
                          </td>
                        </tr>
                      )) : (
                        <tr>
                          <td colSpan={5} style={{ textAlign: 'center', color: '#666' }}>
                            Bu makineye atanmış aktif vardiya veya tanımlı mola bulunamadı. Önce vardiya ataması yapın.
                          </td>
                        </tr>
                      )}
                    </tbody>
                  </table>
                </div>

                <div style={{ display: 'flex', gap: '10px', marginTop: '1rem' }}>
                  <button
                    className="btn btn-primary"
                    onClick={saveMachineBreakPolicies}
                    disabled={savingMachineBreakPolicy}
                    style={{ flex: 1 }}
                  >
                    {savingMachineBreakPolicy ? 'Kaydediliyor...' : 'Kaydet'}
                  </button>
                  <button
                    className="btn btn-secondary"
                    onClick={() => { setShowMachineBreakPolicyModal(false); setSelectedMachineBreakPolicyMachine(null); }}
                    style={{ flex: 1 }}
                  >
                    İptal
                  </button>
                </div>
              </div>
            </div>
          )}
          {showMachineShiftModal && selectedMachineShiftMachine && (
            <div className="modal-overlay" onClick={() => { setShowMachineShiftModal(false); setSelectedMachineShiftMachine(null); }}>
              <div className="modal-content" style={{ maxWidth: '980px' }} onClick={(e) => e.stopPropagation()}>
                <h3>📅 {selectedMachineShiftMachine.name} - Vardiya Atama</h3>
                <p style={{ marginTop: '0.5rem', color: '#666', lineHeight: 1.5 }}>
                  Bu ekranda <strong>hangi vardiyanın hangi tarihler arasında</strong> bu makineye uygulanacağını tanımlarsınız.
                  Liste boş kaydedilirse makine <strong>varsayılan (işaretli) vardiyayı</strong> kullanır.
                </p>
                {(selectedMachineShiftMachine.scheduleStartDate || selectedMachineShiftMachine.scheduleEndDate) && (
                  <div style={{
                    marginTop: '10px',
                    padding: '10px 12px',
                    background: '#f0f9ff',
                    border: '1px solid #bae6fd',
                    borderRadius: '8px',
                    fontSize: '13px',
                    color: '#0c4a6e',
                    lineHeight: 1.45,
                  }}>
                    <strong>Makine planı (schedule):</strong>{' '}
                    {selectedMachineShiftMachine.scheduleStartDate
                      ? String(selectedMachineShiftMachine.scheduleStartDate).substring(0, 10)
                      : '—'}
                    {' – '}
                    {selectedMachineShiftMachine.scheduleEndDate
                      ? String(selectedMachineShiftMachine.scheduleEndDate).substring(0, 10)
                      : '—'}
                    <br />
                    PLC izleme ve “planlı çalışma” yalnızca bu plan tarihleri içinde yapılır. Vardiya atama tarihleri ise rapor/verimlilikte hangi vardiya saatinin sayılacağını belirler; plan tarihleriyle aynı olması önerilir.
                  </div>
                )}

                <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '12px', marginTop: '1rem' }}>
                  <div>
                    <label style={{ display: 'block', marginBottom: '5px', fontSize: '0.85rem', fontWeight: 500 }}>Atama başlangıç tarihi</label>
                    <input
                      type="date"
                      className="form-input"
                      value={machineShiftForm.startDate}
                      onChange={(e) => setMachineShiftForm(prev => ({ ...prev, startDate: e.target.value }))}
                      style={{ width: '100%' }}
                    />
                  </div>
                  <div>
                    <label style={{ display: 'block', marginBottom: '5px', fontSize: '0.85rem', fontWeight: 500 }}>Atama bitiş tarihi</label>
                    <input
                      type="date"
                      className="form-input"
                      value={machineShiftForm.endDate}
                      onChange={(e) => setMachineShiftForm(prev => ({ ...prev, endDate: e.target.value }))}
                      style={{ width: '100%' }}
                    />
                  </div>
                </div>

                <div style={{ display: 'flex', gap: '8px', alignItems: 'center', marginTop: '1rem', flexWrap: 'wrap' }}>
                  <select
                    className="form-select"
                    style={{ minWidth: 260, flex: 1 }}
                    value={machineShiftAddId}
                    onChange={(e) => setMachineShiftAddId(e.target.value)}
                  >
                    <option value="">Vardiya ekle...</option>
                    {shifts
                      .filter((shift) => !machineShiftRows.some((row) => row.shiftId === shift.id))
                      .map((shift) => (
                        <option key={shift.id} value={String(shift.id)}>
                          {shift.name} ({shift.startTime.substring(0, 5)} - {shift.endTime.substring(0, 5)})
                        </option>
                      ))}
                  </select>
                  <button type="button" className="btn btn-secondary" onClick={addMachineShiftRow}>
                    + Listeye ekle
                  </button>
                </div>
                <p style={{ marginTop: '6px', fontSize: '12px', color: '#64748b' }}>
                  Vardiya seçip <strong>Kaydet</strong> de yeterli (+ Listeye ekle zorunlu değil). Birden fazla vardiya için önce listeye ekleyin.
                </p>

                <div className="table-container" style={{ maxHeight: '40vh', overflowY: 'auto', marginTop: '1rem' }}>
                  <table className="data-table">
                    <thead>
                      <tr>
                        <th>Durum</th>
                        <th>Vardiya</th>
                        <th>Saat</th>
                        <th>Başlangıç</th>
                        <th>Bitiş</th>
                        <th></th>
                      </tr>
                    </thead>
                    <tbody>
                      {machineShiftRows.length > 0 ? machineShiftRows.map(row => (
                        <tr key={row.shiftId}>
                          <td>
                            <select
                              className="form-input"
                              value={row.isActive ? 'active' : 'passive'}
                              onChange={(e) => setMachineShiftRows((prev) => prev.map((item) => (
                                item.shiftId === row.shiftId
                                  ? { ...item, isActive: e.target.value === 'active' }
                                  : item
                              )))}
                              style={{ minWidth: '100px', fontSize: '0.9rem' }}
                            >
                              <option value="active">Aktif</option>
                              <option value="passive">Pasif</option>
                            </select>
                          </td>
                          <td><strong>{row.shiftName}</strong></td>
                          <td>{row.shiftTimeLabel || '-'}</td>
                          <td>{machineShiftForm.startDate || '-'}</td>
                          <td>{machineShiftForm.endDate || '-'}</td>
                          <td>
                            <button
                              type="button"
                              className="btn btn-sm btn-danger"
                              onClick={() => removeMachineShiftRow(row.shiftId)}
                            >
                              Kaldır
                            </button>
                          </td>
                        </tr>
                      )) : (
                        <tr>
                          <td colSpan={6} style={{ textAlign: 'center', color: '#666' }}>
                            Vardiya seçin ve Kaydet&apos;e basın — veya + Listeye ekle ile tabloya ekleyin. Boş kayıt = varsayılan vardiya.
                          </td>
                        </tr>
                      )}
                    </tbody>
                  </table>
                </div>

                <div style={{ display: 'flex', gap: '10px', marginTop: '1rem' }}>
                  <button
                    className="btn btn-primary"
                    onClick={saveMachineShiftAssignment}
                    disabled={savingMachineShift}
                    style={{ flex: 1 }}
                  >
                    {savingMachineShift ? 'Kaydediliyor...' : 'Kaydet'}
                  </button>
                  <button
                    className="btn btn-secondary"
                    onClick={() => { setShowMachineShiftModal(false); setSelectedMachineShiftMachine(null); }}
                    style={{ flex: 1 }}
                  >
                    İptal
                  </button>
                </div>
              </div>
            </div>
          )}
        </div>
      )}
      {managementSubTab === 'group' && (
        <MachineGroupAdminPanel />
      )}
      {managementSubTab === 'admin' && (
        <div>
          <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '1rem' }}>
            <div>
              <h3 style={{ margin: 0 }}>🔐 Yönetici Hesapları</h3>
              <p style={{ margin: '0.35rem 0 0', color: '#64748b', fontSize: '0.9rem' }}>
                Admin giriş kullanıcı adı ve şifreleri buradan yönetilir.
              </p>
            </div>
            <button
              className="btn btn-sm btn-primary"
              onClick={() => {
                setEditingAdminUser({ username: '', password: '', isActive: true });
                setShowAdminUserModal(true);
              }}
            >
              + Yönetici Ekle
            </button>
          </div>
          <div className="table-container">
            <table className="data-table">
              <thead>
                <tr>
                  <th>Kullanıcı Adı</th>
                  <th>Durum</th>
                  <th>İşlemler</th>
                </tr>
              </thead>
              <tbody>
                {adminUsers.length === 0 && (
                  <tr>
                    <td colSpan={3} style={{ textAlign: 'center', color: '#94a3b8' }}>Kayıtlı yönetici yok</td>
                  </tr>
                )}
                {adminUsers.map((user) => (
                  <tr key={user.id}>
                    <td><strong>{user.username}</strong></td>
                    <td>{user.isActive ? 'Aktif' : 'Pasif'}</td>
                    <td style={{ display: 'flex', gap: '0.5rem' }}>
                      <button
                        className="btn btn-sm btn-secondary"
                        onClick={() => {
                          setEditingAdminUser({ id: user.id, username: user.username, password: '', isActive: user.isActive });
                          setShowAdminUserModal(true);
                        }}
                      >
                        Düzenle / Şifre
                      </button>
                      {user.isActive && (
                        <button className="btn btn-sm btn-danger" onClick={() => deactivateAdminUser(user.id)}>
                          Pasifleştir
                        </button>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}
      {managementSubTab === 'employee' && (
        <div>
          <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: '1rem' }}>
            <div>
              <h3 style={{ margin: 0 }}>👤 Çalışan Yönetimi</h3>
              <p style={{ margin: '0.35rem 0 0', color: '#64748b', fontSize: '0.9rem' }}>
                Operatör kart numarası ve şifreleri buradan yönetilir. Worker ekranı girişi bu bilgilerle yapılır.
              </p>
            </div>
            <button
              className="btn btn-sm btn-primary"
              onClick={() => {
                setEditingEmployee({ name: '', cardNumber: '', department: '', position: '', password: '' });
                setShowEmployeeModal(true);
              }}
            >
              + Çalışan Ekle
            </button>
          </div>
          <div className="table-container">
            <table className="data-table">
              <thead>
                <tr>
                  <th>Ad Soyad</th>
                  <th>Kart No</th>
                  <th>Departman</th>
                  <th>Pozisyon</th>
                  <th>İşlemler</th>
                </tr>
              </thead>
              <tbody>
                {managedEmployees.length === 0 && (
                  <tr>
                    <td colSpan={5} style={{ textAlign: 'center', color: '#94a3b8' }}>Kayıtlı çalışan yok</td>
                  </tr>
                )}
                {managedEmployees.map((emp) => (
                  <tr key={emp.id}>
                    <td><strong>{emp.name}</strong></td>
                    <td><code>{emp.cardNumber}</code></td>
                    <td>{emp.department || '-'}</td>
                    <td>{emp.position || '-'}</td>
                    <td style={{ display: 'flex', gap: '0.5rem' }}>
                      <button
                        className="btn btn-sm btn-secondary"
                        onClick={async () => {
                          try {
                            const res = await fetch(apiUrl(`/api/employees/${emp.id}`));
                            if (!res.ok) throw new Error('Çalışan bilgisi alınamadı.');
                            const data = await res.json();
                            setEditingEmployee({
                              id: data.id,
                              name: data.name || '',
                              cardNumber: data.cardNumber || '',
                              department: data.department || '',
                              position: data.position || '',
                              password: '',
                            });
                            setShowEmployeeModal(true);
                          } catch {
                            setError('Çalışan bilgisi yüklenemedi.');
                          }
                        }}
                      >
                        Düzenle / Şifre
                      </button>
                      <button className="btn btn-sm btn-danger" onClick={() => deactivateManagedEmployee(emp.id)}>
                        Pasifleştir
                      </button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}
      {managementSubTab === 'shift' && (
        <div>
          <h3>⏰ Vardiya Yönetimi</h3>
          <div style={{ display: 'flex', justifyContent: 'flex-end', marginBottom: '0.75rem' }}>
            <button className="btn btn-sm btn-primary" onClick={() => { setEditingShift(null); setShowShiftBreaksModal(true); }}>+ Vardiya Ekle</button>
          </div>

          {false && showNewShift && (
            <div className="card" style={{ padding: '1rem', marginBottom: '1rem' }}>
              <div className="form-row" style={{ display: 'flex', gap: '0.5rem', flexWrap: 'wrap', alignItems: 'center', marginBottom: '1rem' }}>
                <input type="text" placeholder="Vardiya Adı" value={newShift.name} onChange={(e) => setNewShift(prev => ({ ...prev, name: e.target.value }))} className="production-textbox" style={{ width: '160px', padding: '0.4rem 0.6rem', fontSize: '0.9rem' }} />
                <input type="date" value={newShift.startDate} onChange={(e) => setNewShift(prev => ({ ...prev, startDate: e.target.value }))} className="production-textbox" style={{ width: '140px', padding: '0.4rem 0.6rem', fontSize: '0.9rem' }} />
                <input type="date" value={newShift.endDate} onChange={(e) => setNewShift(prev => ({ ...prev, endDate: e.target.value }))} className="production-textbox" style={{ width: '140px', padding: '0.4rem 0.6rem', fontSize: '0.9rem' }} />
                <input type="time" value={newShift.start} onChange={(e) => setNewShift(prev => ({ ...prev, start: e.target.value }))} className="production-textbox" style={{ width: '130px', padding: '0.4rem 0.6rem', fontSize: '0.9rem' }} />
                <input type="time" value={newShift.end} onChange={(e) => setNewShift(prev => ({ ...prev, end: e.target.value }))} className="production-textbox" style={{ width: '130px', padding: '0.4rem 0.6rem', fontSize: '0.9rem' }} />
                <input type="text" placeholder="Açıklama" value={newShift.description} onChange={(e) => setNewShift(prev => ({ ...prev, description: e.target.value }))} className="production-textbox" style={{ width: '220px', padding: '0.4rem 0.6rem', fontSize: '0.9rem' }} />
              </div>
              
              {/* Molalar Bölümü */}
              <div style={{ padding: '0.75rem', background: '#f8f9fa', borderRadius: '6px', marginBottom: '0.75rem' }}>
                <h4 style={{ fontSize: '0.95rem', marginBottom: '0.5rem' }}>🕐 Molalar (Yemek, Çay vb.)</h4>
                <p style={{ fontSize: '0.8rem', color: '#666', marginBottom: '0.75rem' }}>
                  Bu molalar vardiya süresi içinde ayrı kayıt olarak takip edilir. Örnek: 10 saat vardiya içinde 1 saat mola, hesapta ayrı bir zaman bloğudur.
                </p>
                
                {shiftBreaks.length > 0 && (
                  <div style={{ marginBottom: '0.75rem' }}>
                    {shiftBreaks.map((b, idx) => (
                      <div key={idx} style={{ display: 'flex', alignItems: 'center', gap: '8px', padding: '6px', background: 'white', borderRadius: '4px', marginBottom: '4px', fontSize: '0.85rem' }}>
                        <span style={{ flex: 1, fontWeight: 500 }}>{b.name}</span>
                        <span style={{ color: '#666' }}>{b.startTime.substring(0,5)} - {b.endTime.substring(0,5)}</span>
                        <button className="btn btn-sm btn-danger" onClick={() => setShiftBreaks(shiftBreaks.filter((_, i) => i !== idx))} style={{ padding: '2px 8px', fontSize: '0.75rem' }}>Sil</button>
                      </div>
                    ))}
                  </div>
                )}
                
                <div style={{ display: 'flex', gap: '6px', alignItems: 'end' }}>
                  <input
                    type="text"
                    placeholder="Mola Adı (örn: Yemek)"
                    value={newBreak.name}
                    onChange={(e) => setNewBreak({ ...newBreak, name: e.target.value })}
                    className="production-textbox"
                    style={{ flex: 1, padding: '0.4rem 0.6rem', fontSize: '0.85rem' }}
                  />
                  <input
                    type="time"
                    value={newBreak.start}
                    onChange={(e) => setNewBreak({ ...newBreak, start: e.target.value })}
                    className="production-textbox"
                    style={{ width: '100px', padding: '0.4rem 0.6rem', fontSize: '0.85rem' }}
                  />
                  <input
                    type="time"
                    value={newBreak.end}
                    onChange={(e) => setNewBreak({ ...newBreak, end: e.target.value })}
                    className="production-textbox"
                    style={{ width: '100px', padding: '0.4rem 0.6rem', fontSize: '0.85rem' }}
                  />
                  <button className="btn btn-sm btn-info" onClick={() => {
                    if (!newBreak.name || !newBreak.start || !newBreak.end) {
                      setError('Mola bilgilerini doldurun');
                      return;
                    }
                    const startH = parseInt(newBreak.start.split(':')[0]);
                    const startM = parseInt(newBreak.start.split(':')[1]);
                    const endH = parseInt(newBreak.end.split(':')[0]);
                    const endM = parseInt(newBreak.end.split(':')[1]);
                    const durationHours = ((endH * 60 + endM) - (startH * 60 + startM)) / 60;
                    
                    setShiftBreaks([...shiftBreaks, {
                      name: newBreak.name,
                      startTime: newBreak.start + ':00',
                      endTime: newBreak.end + ':00',
                      durationHours,
                      isActive: true
                    }]);
                    setNewBreak({ name: '', start: '12:00', end: '13:00' });
                  }} style={{ padding: '0.4rem 0.8rem', fontSize: '0.85rem', whiteSpace: 'nowrap' }}>+ Ekle</button>
                </div>
              </div>
              
              <button className="btn btn-primary" onClick={createShift} disabled={isSavingShift} style={{ width: '100%' }}>Vardiyayı Kaydet</button>
            </div>
          )}

          <div className="table-container">
            <table className="data-table">
              <thead>
                <tr>
                  <th>Ad</th>
                  <th>Başlangıç Tarihi</th>
                  <th>Bitiş Tarihi</th>
                  <th>Başlangıç Saati</th>
                  <th>Bitiş Saati</th>
                  <th>Açıklama</th>
                  <th>Varsayılan</th>
                  <th>Aktif</th>
                  <th>İşlemler</th>
                </tr>
              </thead>
              <tbody>
                {shifts.map(s => {
                  const isEditing = !!editRows[s.id];
                  const row = editRows[s.id];
                  return (
                    <React.Fragment key={s.id}>
                    <tr>
                      <td>
                        {isEditing ? (
                          <input type="text" value={row!.name} onChange={(e) => setEditRows(prev => ({ ...prev, [s.id]: { ...row!, name: e.target.value } }))} className="production-textbox" style={{ width: '160px', padding: '0.4rem 0.6rem', fontSize: '0.9rem' }} />
                        ) : (
                          <strong>{s.name}</strong>
                        )}
                      </td>
                      <td>
                        {isEditing ? (
                          <input type="date" value={row!.startDate || ''} onChange={(e) => setEditRows(prev => ({ ...prev, [s.id]: { ...row!, startDate: e.target.value } }))} className="production-textbox" style={{ width: '140px', padding: '0.4rem 0.6rem', fontSize: '0.9rem' }} />
                        ) : (
                          s.startDate || '-'
                        )}
                      </td>
                      <td>
                        {isEditing ? (
                          <input type="date" value={row!.endDate || ''} onChange={(e) => setEditRows(prev => ({ ...prev, [s.id]: { ...row!, endDate: e.target.value } }))} className="production-textbox" style={{ width: '140px', padding: '0.4rem 0.6rem', fontSize: '0.9rem' }} />
                        ) : (
                          s.endDate || '-'
                        )}
                      </td>
                      <td>
                        {isEditing ? (
                          <input type="time" value={row!.start} onChange={(e) => setEditRows(prev => ({ ...prev, [s.id]: { ...row!, start: e.target.value } }))} className="production-textbox" style={{ width: '130px', padding: '0.4rem 0.6rem', fontSize: '0.9rem' }} />
                        ) : (
                          fromApiTimeToHHMM(s.startTime)
                        )}
                      </td>
                      <td>
                        {isEditing ? (
                          <input type="time" value={row!.end} onChange={(e) => setEditRows(prev => ({ ...prev, [s.id]: { ...row!, end: e.target.value } }))} className="production-textbox" style={{ width: '130px', padding: '0.4rem 0.6rem', fontSize: '0.9rem' }} />
                        ) : (
                          fromApiTimeToHHMM(s.endTime)
                        )}
                      </td>
                      <td>
                        {isEditing ? (
                          <input type="text" value={row!.description || ''} onChange={(e) => setEditRows(prev => ({ ...prev, [s.id]: { ...row!, description: e.target.value } }))} className="production-textbox" style={{ width: '220px', padding: '0.4rem 0.6rem', fontSize: '0.9rem' }} />
                        ) : (
                          s.description || '-'
                        )}
                      </td>
                      <td>
                        <div className={`toggle-switch ${togglingDefaultShiftId === s.id ? 'toggle-switch-disabled' : ''}`}>
                          <input
                            className="toggle-switch-checkbox"
                            type="checkbox"
                            id={`shift-default-toggle-${s.id}`}
                            checked={s.isDefault}
                            disabled={togglingDefaultShiftId === s.id}
                            onChange={async (e) => {
                              setTogglingDefaultShiftId(s.id);
                              try {
                                const res = await fetch(apiUrl(`/shifts/${s.id}`), {
                                  method: 'PUT',
                                  headers: { 'Content-Type': 'application/json' },
                                  body: JSON.stringify({ isDefault: e.target.checked })
                                });
                                if (!res.ok) throw new Error('Varsayılan vardiya güncellenemedi');
                                await loadShifts();
                              } catch {
                                setError('Varsayılan vardiya güncellenemedi');
                              } finally {
                                setTogglingDefaultShiftId(null);
                              }
                            }}
                          />
                          <label className="toggle-switch-label" htmlFor={`shift-default-toggle-${s.id}`}>
                            <span className="toggle-switch-inner"></span>
                            <span className="toggle-switch-switch"></span>
                          </label>
                        </div>
                      </td>
                      <td>
                        <div className={`toggle-switch ${togglingShiftId === s.id ? 'toggle-switch-disabled' : ''}`}>
                          <input
                            className="toggle-switch-checkbox"
                            type="checkbox"
                            id={`shift-toggle-${s.id}`}
                            checked={s.isActive}
                            disabled={togglingShiftId === s.id}
                            onChange={async (e) => {
                              setTogglingShiftId(s.id);
                              try {
                                const res = await fetch(apiUrl(`/shifts/${s.id}`), {
                                  method: 'PUT',
                                  headers: { 'Content-Type': 'application/json' },
                                  body: JSON.stringify({ isActive: e.target.checked })
                                });
                                if (!res.ok) throw new Error('Aktiflik güncellenemedi');
                                await loadShifts();
                              } catch {
                                // no-op
                              } finally {
                                setTogglingShiftId(null);
                              }
                            }}
                          />
                          <label className="toggle-switch-label" htmlFor={`shift-toggle-${s.id}`}>
                            <span className="toggle-switch-inner"></span>
                            <span className="toggle-switch-switch"></span>
                          </label>
                        </div>
                      </td>
                      <td>
                        {isEditing ? (
                          <>
                            <button className="btn btn-sm btn-primary" onClick={() => saveShift(s.id)} disabled={isSavingShift}>Kaydet</button>
                            <button className="btn btn-sm btn-secondary" onClick={() => cancelEditShift(s.id)}>Vazgeç</button>
                          </>
                        ) : (
                          <>
                            <button className="btn btn-sm btn-primary" onClick={() => startEditShift(s)}style={{ marginTop:'4px', padding: '4px 10px', fontSize: '0.78rem', lineHeight: 1.1, borderRadius: '6px' }}>✏️ Düzenle</button>


                            <button className="btn btn-sm btn-danger" onClick={() => deleteShift(s.id)} style={{ marginTop:'4px', padding: '4px 10px', fontSize: '0.78rem', lineHeight: 1.1, borderRadius: '6px' }}>🗑️ Sil</button>
                          </>
                        )}
                      </td>
                    </tr>
                  </React.Fragment>
                  );
                })}
                {shifts.length === 0 && (
                  <tr>
                    <td colSpan={6} style={{ textAlign: 'center', color: '#6c757d' }}>Kayıtlı vardiya bulunamadı.</td>
                  </tr>
                )}
              </tbody>
            </table>
          </div>

          {/* Mola Yönetimi Tablosu */}
          <div style={{ marginTop: '2rem' }}>
            <h3>🕐 Mola Yönetimi</h3>
            <div style={{ display: 'flex', justifyContent: 'flex-end', marginBottom: '0.75rem' }}>
              <button 
                className="btn btn-sm btn-primary" 
                onClick={() => {
                  setNewBreakForTable({ shiftId: null, name: '', start: '12:00', end: '13:00' });
                  setShowNewBreakForm(true);
                }}
              >
                + Mola Ekle
              </button>
            </div>

            {/* Yeni Mola Ekleme Formu */}
            {showNewBreakForm && (
              <div className="card" style={{ padding: '1rem', marginBottom: '1rem', background: '#f8f9fa' }}>
                <h4 style={{ fontSize: '0.95rem', marginBottom: '0.75rem' }}>Yeni Mola Ekle</h4>
                <div style={{ display: 'grid', gridTemplateColumns: '2fr 2fr 1fr 1fr auto', gap: '10px', alignItems: 'end' }}>
                  <div>
                    <label style={{ display: 'block', marginBottom: '5px', fontSize: '0.85rem', fontWeight: 500 }}>Vardiya</label>
                    <select
                      value={newBreakForTable.shiftId || ''}
                      onChange={(e) => setNewBreakForTable({ ...newBreakForTable, shiftId: e.target.value ? Number(e.target.value) : null })}
                      className="form-input"
                      style={{ width: '100%', padding: '0.4rem 0.6rem', fontSize: '0.9rem' }}
                    >
                      <option value="">Vardiya Seçin</option>
                      {shifts.map(s => (
                        <option key={s.id} value={s.id}>{s.name} ({fromApiTimeToHHMM(s.startTime)} - {fromApiTimeToHHMM(s.endTime)})</option>
                      ))}
                    </select>
                  </div>
                  <div>
                    <label style={{ display: 'block', marginBottom: '5px', fontSize: '0.85rem', fontWeight: 500 }}>Mola Adı</label>
                    <input
                      type="text"
                      value={newBreakForTable.name}
                      onChange={(e) => setNewBreakForTable({ ...newBreakForTable, name: e.target.value })}
                      className="form-input"
                      placeholder="Yemek Molası"
                      style={{ width: '100%', padding: '0.4rem 0.6rem', fontSize: '0.9rem' }}
                    />
                  </div>
                  <div>
                    <label style={{ display: 'block', marginBottom: '5px', fontSize: '0.85rem', fontWeight: 500 }}>Başlangıç</label>
                    <input
                      type="time"
                      value={newBreakForTable.start}
                      onChange={(e) => setNewBreakForTable({ ...newBreakForTable, start: e.target.value })}
                      className="form-input"
                      style={{ width: '100%', padding: '0.4rem 0.6rem', fontSize: '0.9rem' }}
                    />
                  </div>
                  <div>
                    <label style={{ display: 'block', marginBottom: '5px', fontSize: '0.85rem', fontWeight: 500 }}>Bitiş</label>
                    <input
                      type="time"
                      value={newBreakForTable.end}
                      onChange={(e) => setNewBreakForTable({ ...newBreakForTable, end: e.target.value })}
                      className="form-input"
                      style={{ width: '100%', padding: '0.4rem 0.6rem', fontSize: '0.9rem' }}
                    />
                  </div>
                  <div style={{ display: 'flex', gap: '5px' }}>
                    <button
                      className="btn btn-sm btn-primary"
                      onClick={createShiftBreak}
                      disabled={isSavingBreak}
                    >
                      Kaydet
                    </button>
                    <button
                      className="btn btn-sm btn-secondary"
                      onClick={() => {
                        setNewBreakForTable({ shiftId: null, name: '', start: '12:00', end: '13:00' });
                        setShowNewBreakForm(false);
                      }}
                    >
                      İptal
                    </button>
                  </div>
                </div>
              </div>
            )}

            <div className="table-container">
              <table className="data-table">
                <thead>
                  <tr>
                    <th>Vardiya</th>
                    <th>Mola Adı</th>
                    <th>Başlangıç</th>
                    <th>Bitiş</th>
                    <th>İşlemler</th>
                  </tr>
                </thead>
                <tbody>
                  {allShiftBreaks.map(breakItem => {
                    const isEditing = !!editBreakRows[breakItem.id!];
                    const row = editBreakRows[breakItem.id!];
                    const shift = shifts.find(s => s.id === breakItem.shiftId);
                    
                    return (
                      <tr key={breakItem.id}>
                        <td>
                          {shift ? (
                            <strong>{shift.name}</strong>
                          ) : (
                            <span style={{ color: '#999' }}>Vardiya bulunamadı</span>
                          )}
                        </td>
                        <td>
                          {isEditing ? (
                            <input
                              type="text"
                              value={row.name}
                              onChange={(e) => setEditBreakRows(prev => ({ ...prev, [breakItem.id!]: { ...row, name: e.target.value } }))}
                              className="production-textbox"
                              style={{ width: '100%', padding: '0.4rem 0.6rem', fontSize: '0.9rem' }}
                            />
                          ) : (
                            <strong>{breakItem.name}</strong>
                          )}
                        </td>
                        <td>
                          {isEditing ? (
                            <input
                              type="time"
                              value={row.start}
                              onChange={(e) => setEditBreakRows(prev => ({ ...prev, [breakItem.id!]: { ...row, start: e.target.value } }))}
                              className="production-textbox"
                              style={{ width: '100%', padding: '0.4rem 0.6rem', fontSize: '0.9rem' }}
                            />
                          ) : (
                            fromApiTimeToHHMM(breakItem.startTime)
                          )}
                        </td>
                        <td>
                          {isEditing ? (
                            <input
                              type="time"
                              value={row.end}
                              onChange={(e) => setEditBreakRows(prev => ({ ...prev, [breakItem.id!]: { ...row, end: e.target.value } }))}
                              className="production-textbox"
                              style={{ width: '100%', padding: '0.4rem 0.6rem', fontSize: '0.9rem' }}
                            />
                          ) : (
                            fromApiTimeToHHMM(breakItem.endTime)
                          )}
                        </td>
                        <td>
                          {isEditing ? (
                            <>
                              <button
                                className="btn btn-sm btn-primary"
                                onClick={() => saveBreak(breakItem.id!)}
                                disabled={isSavingBreak}
                                style={{ marginTop:'4px', padding: '4px 10px', fontSize: '0.78rem', lineHeight: 1.1, borderRadius: '6px' }}
                              >
                                Kaydet
                              </button>
                              <button
                                className="btn btn-sm btn-secondary"
                                onClick={() => cancelEditBreak(breakItem.id!)}
                              >
                                Vazgeç
                              </button>
                            </>
                          ) : (
                            <>
                              <button
                                className="btn btn-sm btn-primary"
                                onClick={() => startEditBreak(breakItem)}
                                style={{ marginTop:'4px', padding: '4px 10px', fontSize: '0.78rem', lineHeight: 1.1, borderRadius: '6px' }}
                              >
                                ✏️ Düzenle
                              </button>
                              <button
                                className="btn btn-sm btn-danger"
                                onClick={() => deleteShiftBreak(breakItem.id!)}
                                style={{ marginTop:'4px', padding: '4px 10px', fontSize: '0.78rem', lineHeight: 1.1, borderRadius: '6px' }}
                              >
                                🗑️ Sil
                              </button>
                            </>
                          )}
                        </td>
                      </tr>
                    );
                  })}
                  {allShiftBreaks.length === 0 && (
                    <tr>
                      <td colSpan={5} style={{ textAlign: 'center', color: '#6c757d' }}>
                        Kayıtlı mola bulunamadı.
                      </td>
                    </tr>
                  )}
                </tbody>
              </table>
            </div>
          </div>
        </div>
      )}
    </div>
  );

  const handleTabClick = (tab: 'employees' | 'machines' | 'management' | 'reports' | 'reportCharts' | 'efficiency' | 'planning') => {
    setActiveTab(tab);
    if (tab !== 'reports') setShowReportSubMenu(false);
    if (tab !== 'management') setShowManagementSubMenu(false);
    if (tab !== 'reportCharts') setShowReportChartSubMenu(false);
    if (tab !== 'planning') setShowPlanningSubMenu(false);
  };

  

  const renderReportChartsTab = () => {
    if (activeReportChartSubTab === 'capacity-charts') {
      const formatDuration = (hours: number) => {
        const totalMinutes = Math.max(0, Math.round(Number(hours || 0) * 60));
        const hh = Math.floor(totalMinutes / 60);
        const mm = totalMinutes % 60;
        if (hh > 0) return `${hh} s ${mm} dk`;
        return `${mm} dk`;
      };
      return (
        <div className="admin-content-section">
          <h2>📊 Kapasite & Performans</h2>
          <div className="report-filters" style={{ marginTop: '8px', display: 'flex', gap: '8px', alignItems: 'center' }}>
            <input type="date" className="form-input" value={reportStart} onChange={(e)=>setReportStart(e.target.value)} style={{ width: '140px', padding: '6px 8px', fontSize: '13px' }} />
            <input type="date" className="form-input" value={reportEnd} onChange={(e)=>setReportEnd(e.target.value)} style={{ width: '140px', padding: '6px 8px', fontSize: '13px' }} />
            <button className="btn btn-primary" onClick={fetchReports} style={{ padding: '6px 12px', fontSize: '13px' }}>Raporları Güncelle</button>
          </div>

          <div style={{ marginTop:'20px' }}>
            <h3 style={{ fontSize:'18px', fontWeight:600, color:'#0f172a', marginBottom:'12px' }}>📈 Makine Kapasite & Doluluk</h3>
            <div style={{ display:'grid', gridTemplateColumns:'repeat(auto-fit, minmax(320px, 1fr))', gap:'20px' }}>
              <section style={{ background:'#fff', borderRadius:'12px', boxShadow:'0 2px 8px rgba(0,0,0,0.08)', padding:'20px' }}>
                <div style={{ display:'flex', justifyContent:'space-between', alignItems:'flex-start', marginBottom:'12px' }}>
                  <h4 style={{ margin:0 }}>⚙️ Kapasite Doluluk Oranları</h4>
                  <span style={{ fontSize:'11px', color:'#64748b' }}>Etkin Süre / Planlanan Süre</span>
                </div>
                {machineReport && machineReport.length > 0 ? (
                  <table className="data-table compact">
                    <thead>
                      <tr>
                        <th>Makine</th>
                        <th>Planlanan Süre</th>
                        <th>Etkin Süre</th>
                        <th>Doluluk %</th>
                      </tr>
                    </thead>
                    <tbody>
                      {machineReport
                        .map((m:any) => {
                          // Use backend values directly, no recalculation
                          return {
                            key: m.machineId || m.machineName,
                            name: m.machineName,
                            plannedTime: Number(m.totalShiftHours ?? m.totalShiftHoursInRange ?? 0),
                            effectiveTime: Number(m.effectiveHours ?? 0),
                            capacityPercent: Number(m.capacityUtilizationPercent ?? 0)
                          };
                        })
                        .filter(row => row.plannedTime > 0 || row.effectiveTime > 0)
                        .sort((a,b)=> b.capacityPercent - a.capacityPercent)
                        .slice(0,5)
                        .map(row => (
                          <tr key={row.key}>
                            <td>{row.name}</td>
                            <td>{row.plannedTime > 0 ? `${row.plannedTime.toFixed(1)} s` : '-'}</td>
                            <td>{row.effectiveTime > 0 ? `${row.effectiveTime.toFixed(1)} s` : '-'}</td>
                            <td>{row.plannedTime > 0 ? `${row.capacityPercent.toFixed(1)}%` : '-'}</td>
                          </tr>
                        ))}
                    </tbody>
                  </table>
                ) : (
                  <div style={{ color:'#6b7280' }}>Makine verisi bulunamadı.</div>
                )}
                <p style={{ fontSize:'12px', color:'#6b7280', marginTop:'10px' }}>
                  Doluluk % = (Etkin Üretim Süresi ÷ Planlanan Kapasite Süresi) × 100
                </p>
              </section>

              <section style={{ background:'#fff', borderRadius:'12px', boxShadow:'0 2px 8px rgba(0,0,0,0.08)', padding:'20px' }}>
                <div style={{ display:'flex', justifyContent:'space-between', alignItems:'center', marginBottom:'12px' }}>
                  <h4 style={{ margin:0 }}>🏭 Makine Planlanan vs Gerçekleşen</h4>
                  <small style={{ color:'#6b7280' }}>En yüksek 5 makine</small>
                </div>
                {machineReport && machineReport.length > 0 ? (
                  <div style={{ display:'flex', flexDirection:'column', gap:'14px' }}>
                    {machineReport
                      .filter((m:any)=> Number(m.targetProduction || 0) > 0 || Number(m.actualProduction || 0) > 0)
                      .sort((a:any,b:any)=> Number(b.capacityUtilizationPercent || 0) - Number(a.capacityUtilizationPercent || 0))
                      .slice(0,5)
                      .map((row:any) => {
                        const planned = Number(row.targetProduction || 0);
                        const actual = Number(row.actualProduction || 0);
                        const cap = planned > 0 ? (actual / planned) * 100 : 0;
                        const maxValue = Math.max(planned, actual, 1);
                        return (
                          <div key={row.machineId || row.machineName} style={{ border:'1px solid #e5e7eb', borderRadius:'10px', padding:'12px' }}>
                            <div style={{ display:'flex', justifyContent:'space-between', alignItems:'center', marginBottom:'4px' }}>
                              <div style={{ fontWeight:600 }}>{row.machineName}</div>
                              <span style={{ fontSize:'12px', color: cap >= 100 ? '#15803d' : cap >= 80 ? '#d97706' : '#b91c1c' }}>
                                %{cap.toFixed(1)}
                              </span>
                            </div>
                            <div style={{ display:'grid', gridTemplateColumns:'repeat(2, minmax(0, 1fr))', gap:'6px', fontSize:'12px', color:'#6b7280', marginBottom:'6px' }}>
                              <div>Hedef: <strong>{planned}</strong></div>
                              <div>Gerçek: <strong>{actual}</strong></div>
                            </div>
                            <div style={{ position:'relative', height:'32px' }}>
                              <div style={{ position:'absolute', inset:0, borderRadius:'6px', background:'#eef2ff' }}></div>
                              <div style={{
                                position:'absolute',
                                left:0,
                                top:0,
                                bottom:0,
                                width:`${(planned / maxValue) * 100}%`,
                                borderRadius:'6px',
                                background:'linear-gradient(90deg,#c7d2fe,#4338ca)'
                              }}></div>
                              <div style={{
                                position:'absolute',
                                left:0,
                                top:0,
                                bottom:0,
                                width:`${(Math.min(actual, maxValue) / maxValue) * 100}%`,
                                borderRadius:'6px',
                                background: cap >= 100 ? 'linear-gradient(90deg,#34d399,#059669)'
                                  : cap >= 80 ? 'linear-gradient(90deg,#fde68a,#f59e0b)'
                                  : 'linear-gradient(90deg,#fecaca,#ef4444)',
                                boxShadow:'0 1px 4px rgba(0,0,0,0.08)'
                              }}></div>
                            </div>
                          </div>
                        );
                      })}
                  </div>
                ) : (
                  <div style={{ color:'#6b7280' }}>Makine verisi bulunamadı.</div>
                )}
              </section>
            </div>
          </div>

          <div style={{ marginTop:'32px' }}>
            <h3 style={{ fontSize:'18px', fontWeight:600, color:'#0f172a', marginBottom:'12px' }}>🎯 Üretim & Çalışan Hedefleri</h3>
            <section style={{ background:'#fff', borderRadius:'12px', boxShadow:'0 2px 8px rgba(0,0,0,0.08)', padding:'20px' }}>
              <h4 style={{ marginBottom:'12px' }}>Üretim Emri Verimliliği</h4>
              {productionOrderChartData && productionOrderChartData.length > 0 ? (
                <table className="data-table compact">
                  <thead>
                    <tr>
                      <th>Üretim Emri</th>
                      <th>Planlanan Üretim</th>
                      <th>Gerçek Üretim</th>
                      <th>Verimlilik %</th>
                    </tr>
                  </thead>
                  <tbody>
                    {productionOrderChartData
                      .map(order => {
                        const planned = Number(order.plannedQuantity ?? 0);
                        const actual = Number(order.actualQuantity ?? 0);
                        const efficiency = planned > 0 ? (actual / planned) * 100 : 0;
                        return {
                          key: order.id,
                          label: `${order.orderCode} • ${order.productName}`,
                          planned,
                          actual,
                          efficiency
                        };
                      })
                      .filter(row => row.planned > 0 || row.actual > 0)
                      .sort((a,b)=> b.efficiency - a.efficiency)
                      .slice(0,5)
                      .map(row => (
                        <tr key={row.key}>
                          <td>{row.label}</td>
                          <td>{row.planned}</td>
                          <td>{row.actual}</td>
                          <td>{row.planned > 0 ? `${row.efficiency.toFixed(1)}%` : '-'}</td>
                        </tr>
                      ))}
                  </tbody>
                </table>
              ) : (
                <div style={{ color:'#6b7280' }}>Üretim verisi bulunamadı.</div>
              )}
            </section>
          </div>

          {(employeeReport && employeeReport.length > 0) || (productionOrderChartData && productionOrderChartData.length > 0) || (machineReport && machineReport.length > 0) ? (
            <div style={{ display:'grid', gridTemplateColumns:'repeat(auto-fit, minmax(360px, 1fr))', gap:'24px', marginTop:'24px' }}>
              {employeeReport && employeeReport.length > 0 && (
                <section style={{ background:'#fff', borderRadius:'12px', boxShadow:'0 2px 10px rgba(0,0,0,0.08)', padding:'20px' }}>
                  <div style={{ display:'flex', justifyContent:'space-between', alignItems:'center', marginBottom:'12px' }}>
                    <h3 style={{ margin:0 }}>👥 Çalışan Bazlı Planlanan vs Gerçekleşen</h3>
                    <small style={{ color:'#6b7280' }}>İlk 8 çalışan</small>
                  </div>
                  {(() => {
                    const data = employeeReport
                      .map((row:any) => {
                        const plannedPerEmployee = Number(row.plannedProductionPerEmployee ?? 0);
                        const fallbackPlan = plannedPerEmployee > 0
                          ? plannedPerEmployee
                          : Number(row.plannedProduction ?? row.targetProduction ?? 0);
                        const actualValue = Number(row.productionCount ?? 0);
                        const performance = fallbackPlan > 0 ? (actualValue / fallbackPlan) * 100 : 0;
                        return {
                          key: row.employeeId,
                          name: row.employeeName,
                          plannedValue: fallbackPlan,
                          actualValue,
                          performance
                        };
                      })
                      .filter(row => row.plannedValue > 0 || row.actualValue > 0)
                      .sort((a,b)=> b.performance - a.performance)
                      .slice(0,8);
                    if (data.length === 0) {
                      return <div style={{ color:'#94a3b8' }}>Çalışan verisi bulunamadı.</div>;
                    }
                    const maxValue = Math.max(...data.map(row => Math.max(row.plannedValue, row.actualValue)), 1);
                    return (
                      <div style={{ display:'flex', flexDirection:'column', gap:'14px' }}>
                        {data.map(row => (
                          <div key={row.key} style={{ paddingBottom:'8px', borderBottom:'1px solid #e5e7eb' }}>
                            <div style={{ display:'flex', justifyContent:'space-between', marginBottom:'4px', alignItems:'center' }}>
                              <div style={{ fontWeight:600 }}>{row.name}</div>
                              <div style={{ fontSize:'12px', color: row.performance >= 100 ? '#16a34a' : row.performance >= 80 ? '#d97706' : '#dc2626' }}>
                                %{row.performance.toFixed(1)}
                              </div>
                            </div>
                            <div style={{ display:'grid', gridTemplateColumns:'repeat(auto-fit, minmax(140px, 1fr))', gap:'6px', fontSize:'12px', color:'#6b7280', marginBottom:'6px' }}>
                              <div>Planlanan Üretim Miktarı: <strong>{row.plannedValue}</strong></div>
                              <div>Gerçekleşen Üretim Miktarı: <strong>{row.actualValue}</strong></div>
                              <div>Hedefe Oran: <strong>{row.plannedValue > 0 ? `${row.performance.toFixed(1)}%` : '-'}</strong></div>
                            </div>
                            <div style={{ position:'relative', height:'40px' }}>
                              <div style={{ position:'absolute', inset:0, borderRadius:'10px', background:'#e5e7eb' }}></div>
                              <div style={{ position:'absolute', inset:'7px', borderRadius:'8px', background:'rgba(59,130,246,0.12)' }}></div>
                              <div style={{
                                position:'absolute',
                                left:'7px',
                                top:'7px',
                                bottom:'7px',
                                width:`${(row.plannedValue / maxValue) * 100}%`,
                                borderRadius:'8px',
                                background:'linear-gradient(90deg,#93c5fd,#3b82f6)'
                              }}></div>
                              <div style={{
                                position:'absolute',
                                left:'7px',
                                top:'7px',
                                bottom:'7px',
                                width:`${(row.actualValue / maxValue) * 100}%`,
                                borderRadius:'8px',
                                background: row.performance >= 100 ? 'linear-gradient(90deg,#34d399,#059669)'
                                  : row.performance >= 80 ? 'linear-gradient(90deg,#fbbf24,#f59e0b)'
                                  : 'linear-gradient(90deg,#f87171,#ef4444)',
                                boxShadow: row.performance >= 100 ? '0 2px 6px rgba(5,150,105,0.35)'
                                  : row.performance >= 80 ? '0 2px 6px rgba(245,158,11,0.35)'
                                  : '0 2px 6px rgba(239,68,68,0.35)'
                              }}></div>
                            </div>
                          </div>
                        ))}
                      </div>
                    );
                  })()}
                </section>
              )}

              {employeeReport && employeeReport.length > 0 && (() => {
                const donutData = employeeReport
                  .map((row:any) => {
                    const plannedPerEmployee = Number(row.plannedProductionPerEmployee ?? 0);
                    const fallbackPlan = plannedPerEmployee > 0
                      ? plannedPerEmployee
                      : Number(row.plannedProduction ?? row.targetProduction ?? 0);
                    const actualValue = Number(row.productionCount ?? 0);
                    const performance = fallbackPlan > 0 ? (actualValue / fallbackPlan) * 100 : 0;
                    return {
                      key: row.employeeId,
                      name: row.employeeName,
                      plannedValue: fallbackPlan,
                      actualValue,
                      performance
                    };
                  })
                  .filter(row => row.plannedValue > 0 || row.actualValue > 0)
                  .sort((a,b)=> b.performance - a.performance)
                  .slice(0,4);
                if (donutData.length === 0) return null;
                const radius = 42;
                const circumference = 2 * Math.PI * radius;
                return (
                  <section style={{ background:'#fff', borderRadius:'12px', boxShadow:'0 2px 10px rgba(0,0,0,0.08)', padding:'20px' }}>
                    <div style={{ display:'flex', justifyContent:'space-between', alignItems:'center', marginBottom:'12px' }}>
                      <h3 style={{ margin:0 }}>🟢 Kişi Bazı Pasta Grafikleri</h3>
                      <small style={{ color:'#6b7280' }}>Hedefe göre gerçekleşen</small>
                    </div>
                    <div style={{ display:'grid', gridTemplateColumns:'repeat(auto-fit, minmax(220px, 1fr))', gap:'16px' }}>
                      {donutData.map((row, idx) => {
                        const gradientId = `actualGradient-${row.key ?? idx}`;
                        const total = Math.max(row.plannedValue, row.actualValue, 1);
                        const actualPortion = Math.min(row.actualValue / total, 1);
                        const dashOffset = circumference * (1 - actualPortion);
                        const plannedLabel = row.plannedValue;
                        const actualLabel = row.actualValue;
                        return (
                          <div key={row.key} style={{ border:'1px solid #e5e7eb', borderRadius:'12px', padding:'12px', display:'flex', flexDirection:'column', alignItems:'center', gap:'8px' }}>
                            <div style={{ fontWeight:600 }}>{row.name}</div>
                            <svg width="140" height="140" viewBox="0 0 140 140">
                              <g transform="rotate(-90 70 70)">
                                <circle cx="70" cy="70" r={radius} stroke="#e5e7eb" strokeWidth="12" fill="none" />
                                <circle
                                  cx="70"
                                  cy="70"
                                  r={radius}
                                  stroke={`url(#${gradientId})`}
                                  strokeWidth="12"
                                  fill="none"
                                  strokeDasharray={circumference}
                                  strokeDashoffset={dashOffset}
                                  strokeLinecap="round"
                                />
                              </g>
                              <defs>
                                <linearGradient id={gradientId} x1="0%" y1="0%" x2="100%" y2="0%">
                                  <stop offset="0%" stopColor="#34d399" />
                                  <stop offset="100%" stopColor="#059669" />
                                </linearGradient>
                              </defs>
                              <text x="70" y="65" textAnchor="middle" fontSize="18" fontWeight="700">{`${row.performance.toFixed(0)}%`}</text>
                              <text x="70" y="85" textAnchor="middle" fontSize="11" fill="#6b7280">Performans</text>
                            </svg>
                            <div style={{ fontSize:'12px', color:'#6b7280', display:'flex', flexDirection:'column', gap:'2px', textAlign:'center' }}>
                              <span>Hedef: <strong>{plannedLabel}</strong></span>
                              <span>Gerçekleşen: <strong>{actualLabel}</strong></span>
                            </div>
                          </div>
                        );
                      })}
                    </div>
                  </section>
                );
              })()}

              <section style={{ background:'#fff', borderRadius:'12px', boxShadow:'0 2px 10px rgba(0,0,0,0.08)', padding:'20px' }}>
                <div style={{ display:'flex', justifyContent:'space-between', alignItems:'center', marginBottom:'12px' }}>
                  <h3 style={{ margin:0 }}>👥 Sipariş Bazında Kişi Başı Üretim</h3>
                  <small style={{ color:'#6b7280' }}>Planlanan vs Gerçekleşen</small>
                </div>
                {(() => {
                  const data = (productionOrderChartData || [])
                    .filter(order => order.plannedQuantity > 0 || order.actualQuantity > 0)
                    .map(order => {
                      const employeeCount = Math.max(order.plannedEmployeeCount || 0, 1);
                      const plannedPerEmployee = order.plannedQuantity / employeeCount;
                      const actualPerEmployee = order.actualQuantity / employeeCount;
                      const performance = plannedPerEmployee > 0 ? (actualPerEmployee / plannedPerEmployee) * 100 : 0;
                      return {
                        key: order.id,
                        label: `${order.orderCode} • ${order.productName}`,
                        plannedQuantity: order.plannedQuantity,
                        actualQuantity: order.actualQuantity,
                        employeeCount,
                        plannedPerEmployee,
                        actualPerEmployee,
                        performance
                      };
                    })
                    .sort((a,b) => b.performance - a.performance)
                    .slice(0,6);
                  if (data.length === 0) {
                    return <div style={{ color:'#94a3b8' }}>Sipariş verisi bulunamadı.</div>;
                  }
                  const maxValue = Math.max(...data.map(row => Math.max(row.plannedPerEmployee, row.actualPerEmployee)), 1);
                  return (
                    <div style={{ display:'flex', flexDirection:'column', gap:'14px' }}>
                      {data.map(row => (
                        <div key={row.key}>
                          <div style={{ fontWeight:600, marginBottom:'4px' }}>{row.label}</div>
                          <div style={{ display:'grid', gridTemplateColumns:'repeat(auto-fit, minmax(150px, 1fr))', gap:'8px', fontSize:'12px', color:'#6b7280', marginBottom:'6px' }}>
                            <div>Planlanan Üretim Miktarı: <strong>{row.plannedQuantity}</strong></div>
                            <div>Gerçek Üretim Miktarı: <strong>{row.actualQuantity}</strong></div>
                            <div>Çalışan Sayısı: <strong>{row.employeeCount}</strong></div>
                            <div>Kişi Başı Planlanan: <strong>{row.plannedPerEmployee.toFixed(1)}</strong></div>
                            <div>Kişi Başı Gerçek: <strong>{row.actualPerEmployee.toFixed(1)}</strong></div>
                            <div>Performans: <strong>{row.performance.toFixed(1)}%</strong></div>
                          </div>
                          <div style={{ position:'relative', height:'42px' }}>
                            <div style={{ position:'absolute', inset:0, borderRadius:'10px', background:'#e5e7eb' }}></div>
                            <div style={{ position:'absolute', inset:'8px', borderRadius:'8px', background:'rgba(59,130,246,0.12)' }}></div>
                            <div style={{
                              position:'absolute',
                              left:'8px',
                              top:'8px',
                              bottom:'8px',
                              width:`${(row.plannedPerEmployee / maxValue) * 100}%`,
                              borderRadius:'8px',
                              background:'linear-gradient(90deg,#93c5fd,#3b82f6)'
                            }}></div>
                            <div style={{
                              position:'absolute',
                              left:'8px',
                              top:'8px',
                              bottom:'8px',
                              width:`${(row.actualPerEmployee / maxValue) * 100}%`,
                              borderRadius:'8px',
                              background: row.performance >= 100 ? 'linear-gradient(90deg,#34d399,#059669)'
                                : row.performance >= 80 ? 'linear-gradient(90deg,#fbbf24,#f59e0b)'
                                : 'linear-gradient(90deg,#f87171,#ef4444)',
                              boxShadow: row.performance >= 100 ? '0 2px 6px rgba(5,150,105,0.35)'
                                : row.performance >= 80 ? '0 2px 6px rgba(245,158,11,0.35)'
                                : '0 2px 6px rgba(239,68,68,0.35)'
                            }}></div>
                          </div>
                        </div>
                      ))}
                    </div>
                  );
                })()}
              </section>
            </div>
          ) : (
            <div style={{ marginTop:'24px', textAlign:'center', color:'#94a3b8' }}>
              Kapasite grafikleri için veri bulunamadı.
            </div>
          )}
        </div>
      );
    }

    if (activeReportChartSubTab === 'production-charts') {
      return (
        <div className="admin-content-section">
          <h2>📋 Üretim Emirleri Grafikleri</h2>
          <div className="report-filters" style={{ marginTop: '8px', display: 'flex', gap: '8px', alignItems: 'center' }}>
            <input type="date" className="form-input" value={reportStart} onChange={(e)=>setReportStart(e.target.value)} style={{ width: '140px', padding: '6px 8px', fontSize: '13px' }} />
            <input type="date" className="form-input" value={reportEnd} onChange={(e)=>setReportEnd(e.target.value)} style={{ width: '140px', padding: '6px 8px', fontSize: '13px' }} />
            <button className="btn btn-primary" onClick={fetchReports} style={{ padding: '6px 12px', fontSize: '13px' }}>Grafikleri Güncelle</button>
          </div>

          {productionOrderChartData && productionOrderChartData.length > 0 ? (
            <div style={{ marginTop: '16px' }}>
              <div style={{ display: 'flex', gap: '8px', alignItems: 'center', marginBottom: '8px' }}>
                <div style={{ fontWeight: 600 }}>📊 Üretim Emirleri - Planlanan vs Gerçekleşen</div>
              </div>
              
              {/* Modern Column Chart */}
              <div style={{ 
                display: 'grid',
                gridTemplateColumns: 'repeat(auto-fit, minmax(280px, 1fr))',
                gap: '20px', 
                padding: '20px',
                background: '#f8f9fa',
                borderRadius: '8px',
                marginTop: '16px'
              }}>
                {productionOrderChartData.map((order, index) => {
                  // Tüm değerler arasından maksimumu bul (tüm siparişler için)
                  const allPlanned = productionOrderChartData.map(o => o.plannedQuantity);
                  const allActual = productionOrderChartData.map(o => o.actualQuantity);
                  const maxValue = Math.max(...allPlanned, ...allActual, 1);
                  
                  const plannedHeight = (order.plannedQuantity / maxValue) * 100;
                  const actualHeight = (order.actualQuantity / maxValue) * 100;
                  const progressPercent = order.plannedQuantity > 0 ? (order.actualQuantity / order.plannedQuantity) * 100 : 0;
              
                  return (
                    <div key={order.id} style={{ 
                      padding: '20px',
                      background: 'white',
                      borderRadius: '12px',
                      boxShadow: '0 2px 8px rgba(0,0,0,0.1)',
                      display: 'flex',
                      flexDirection: 'column',
                      gap: '15px'
                    }}>
                      {/* Başlık */}
                      <div style={{ textAlign: 'center' }}>
                        <div style={{ fontWeight: '700', fontSize: '16px', color: '#1f2937', marginBottom: '4px' }}>
                          {order.orderCode}
                        </div>
                        <div style={{ fontSize: '13px', color: '#6b7280' }}>
                          {order.productName} • {order.machineName}
                        </div>
                        <div style={{ 
                          fontSize: '20px', 
                          color: progressPercent >= 100 ? '#059669' : progressPercent >= 80 ? '#d97706' : '#dc2626',
                          fontWeight: '700',
                          marginTop: '8px'
                        }}>
                          %{progressPercent.toFixed(0)}
                        </div>
                      </div>
                      
                      {/* Column Chart - TAMAMEN YENİ YAKLAŞIM */}
                      <div style={{ 
                        display: 'flex', 
                        justifyContent: 'center',
                        gap: '50px',
                        padding: '20px'
                      }}>
                        {/* Planlanan Çubuk */}
                        <div style={{ textAlign: 'center', width: '80px' }}>
                          <div style={{ fontSize: '16px', fontWeight: '700', color: '#3b82f6', marginBottom: '8px' }}>
                            {order.plannedQuantity}
                          </div>
                          <div style={{ height: '200px', display: 'flex', alignItems: 'flex-end', justifyContent: 'center' }}>
                            <div style={{
                              width: '60px',
                              height: `${plannedHeight}%`,
                              background: 'linear-gradient(180deg, #60a5fa 0%, #3b82f6 100%)',
                              borderRadius: '6px 6px 0 0',
                              boxShadow: '0 4px 10px rgba(59, 130, 246, 0.4)',
                              border: '2px solid #3b82f6',
                              minHeight: '5px'
                            }}></div>
                          </div>
                          <div style={{ fontSize: '13px', fontWeight: '600', color: '#374151', marginTop: '8px' }}>
                            Planlanan
                          </div>
                        </div>
                        
                        {/* Gerçekleşen Çubuk */}
                        <div style={{ textAlign: 'center', width: '80px' }}>
                          <div style={{ 
                            fontSize: '16px', 
                            fontWeight: '700', 
                            color: progressPercent >= 100 ? '#10b981' : progressPercent >= 80 ? '#f59e0b' : '#ef4444',
                            marginBottom: '8px'
                          }}>
                            {order.actualQuantity}
                          </div>
                          <div style={{ height: '200px', display: 'flex', alignItems: 'flex-end', justifyContent: 'center' }}>
                            <div style={{
                              width: '60px',
                              height: `${actualHeight}%`,
                              background: progressPercent >= 100 
                                ? 'linear-gradient(180deg, #34d399 0%, #10b981 100%)'
                                : progressPercent >= 80 
                                ? 'linear-gradient(180deg, #fbbf24 0%, #f59e0b 100%)'
                                : 'linear-gradient(180deg, #f87171 0%, #ef4444 100%)',
                              borderRadius: '6px 6px 0 0',
                              boxShadow: progressPercent >= 100 
                                ? '0 4px 10px rgba(16, 185, 129, 0.4)'
                                : progressPercent >= 80 
                                ? '0 4px 10px rgba(245, 158, 11, 0.4)'
                                : '0 4px 10px rgba(239, 68, 68, 0.4)',
                              border: `2px solid ${progressPercent >= 100 ? '#10b981' : progressPercent >= 80 ? '#f59e0b' : '#ef4444'}`,
                              minHeight: '5px'
                            }}></div>
                          </div>
                          <div style={{ fontSize: '13px', fontWeight: '600', color: '#374151', marginTop: '8px' }}>
                            Gerçekleşen
                          </div>
                        </div>
                      </div>
                      
                      {/* Durum Badge - Alt kısımda */}
                      <div style={{ textAlign: 'center', paddingTop: '12px', borderTop: '2px solid #e5e7eb' }}>
                        <span style={{
                          padding: '6px 14px',
                          borderRadius: '20px',
                          fontSize: '12px',
                          fontWeight: '600',
                          background: order.status === 'Completed' ? '#dcfce7' : 
                                     order.status === 'InProgress' ? '#fef3c7' : 
                                     order.status === 'Planned' ? '#e0e7ff' : '#fecaca',
                          color: order.status === 'Completed' ? '#166534' : 
                                 order.status === 'InProgress' ? '#92400e' : 
                                 order.status === 'Planned' ? '#3730a3' : '#991b1b',
                          boxShadow: '0 2px 4px rgba(0,0,0,0.1)'
                        }}>
                          {order.status === 'Planned' && '📅 Planlanan'}
                          {order.status === 'InProgress' && '⚙️ Devam Eden'}
                          {order.status === 'Completed' && '✅ Tamamlandı'}
                          {order.status === 'Cancelled' && '❌ İptal'}
                        </span>
                      </div>
                    </div>
                  );
                })}
              </div>
              
              {/* Özet İstatistikler */}
              <div style={{ 
                display: 'grid', 
                gridTemplateColumns: 'repeat(auto-fit, minmax(200px, 1fr))', 
                gap: '16px', 
                marginTop: '20px' 
              }}>
                {(() => {
                  const totalPlanned = productionOrderChartData.reduce((sum, order) => sum + order.plannedQuantity, 0);
                  const totalActual = productionOrderChartData.reduce((sum, order) => sum + order.actualQuantity, 0);
                  const completedOrders = productionOrderChartData.filter(order => order.status === 'Completed').length;
                  const inProgressOrders = productionOrderChartData.filter(order => order.status === 'InProgress').length;
                  const plannedOrders = productionOrderChartData.filter(order => order.status === 'Planned').length;
                  const overallProgress = totalPlanned > 0 ? (totalActual / totalPlanned) * 100 : 0;
                  
                  return (
                    <>
                      <div style={{ 
                        padding: '16px', 
                        background: 'white', 
                        borderRadius: '8px', 
                        boxShadow: '0 1px 3px rgba(0,0,0,0.1)',
                        textAlign: 'center'
                      }}>
                        <div style={{ fontSize: '24px', fontWeight: '700', color: '#1f2937' }}>
                          {totalPlanned.toLocaleString()}
                        </div>
                        <div style={{ fontSize: '12px', color: '#6b7280', marginTop: '4px' }}>
                          Toplam Planlanan
                        </div>
                      </div>
                      
                      <div style={{ 
                        padding: '16px', 
                        background: 'white', 
                        borderRadius: '8px', 
                        boxShadow: '0 1px 3px rgba(0,0,0,0.1)',
                        textAlign: 'center'
                      }}>
                        <div style={{ fontSize: '24px', fontWeight: '700', color: '#059669' }}>
                          {totalActual.toLocaleString()}
                        </div>
                        <div style={{ fontSize: '12px', color: '#6b7280', marginTop: '4px' }}>
                          Toplam Gerçekleşen
                        </div>
                      </div>
                      
                      <div style={{ 
                        padding: '16px', 
                        background: 'white', 
                        borderRadius: '8px', 
                        boxShadow: '0 1px 3px rgba(0,0,0,0.1)',
                        textAlign: 'center'
                      }}>
                        <div style={{ fontSize: '24px', fontWeight: '700', color: overallProgress >= 100 ? '#059669' : overallProgress >= 80 ? '#d97706' : '#dc2626' }}>
                          {overallProgress.toFixed(1)}%
                        </div>
                        <div style={{ fontSize: '12px', color: '#6b7280', marginTop: '4px' }}>
                          Genel İlerleme
                        </div>
                      </div>
                      
                      <div style={{ 
                        padding: '16px', 
                        background: 'white', 
                        borderRadius: '8px', 
                        boxShadow: '0 1px 3px rgba(0,0,0,0.1)',
                        textAlign: 'center'
                      }}>
                        <div style={{ fontSize: '24px', fontWeight: '700', color: '#1f2937' }}>
                          {completedOrders}
                        </div>
                        <div style={{ fontSize: '12px', color: '#6b7280', marginTop: '4px' }}>
                          Tamamlanan Emirler
                        </div>
                      </div>
                    </>
                  );
                })()}
              </div>
            </div>
          ) : (
            <div style={{ marginTop: '16px', padding: '20px', textAlign: 'center', color: '#6c757d' }}>
              Üretim emri verisi yok. Lütfen tarih seçip "Grafikleri Güncelle" butonuna basın.
            </div>
          )}
        </div>
      );
    }else if (activeReportChartSubTab === 'machine-charts') {
          // Değişkenler if dışına taşındı, değer ataması if içinde
          let dataOverflowMinutes = 0;
          if (machineReport && machineReport.length > 0) {
            const selectedMachineId = machineChartMachineId === 'all' ? null : Number(machineChartMachineId);
            const pick = selectedMachineId === null ? null : machineReport.find((x:any)=> Number(x.machineId) === selectedMachineId);
            if (pick) {
              const isLiveRange = isSingleDayLiveReport(reportStart, reportEnd);
              const chartMetrics = getMachineChartMetrics(
                [pick],
                machineChartShiftIds,
                machineChartAssignedShifts,
                isLiveRange,
                shifts,
                reportStart,
                reportEnd
              );
              if (chartMetrics) {
                const netWorkingMin = Math.round(chartMetrics.workingHours * 60);
                const downtimeMin = Math.round((chartMetrics.breakdownHours + chartMetrics.makineBaslatilmadiHours) * 60);
                const excludedMin = Math.round(chartMetrics.excludedBreakHours * 60);
                const elapsedMin = Math.round(chartMetrics.shiftHours * 60);
                // Net çalışma + net duruş + planlı mola (mola dahil değil) ≈ geçen süre
                dataOverflowMinutes = netWorkingMin + downtimeMin + excludedMin - elapsedMin;
              } else {
                const netWorkingMin = Math.round(Number(pick.effectiveHours ?? pick.EffectiveHours ?? 0) * 60);
                const downtimeMin = Math.round(
                  Number(pick.breakdownHours ?? pick.BreakdownHours ?? 0) * 60
                  + Number(pick.makineBaslatilmadiHours ?? pick.MakineBaslatilmadiHours ?? 0) * 60
                );
                const excludedMin = Math.round(Number(pick.excludedBreakHours ?? pick.ExcludedBreakHours ?? 0) * 60);
                const elapsedMin = Math.round(Number(pick.elapsedShiftHours ?? pick.ElapsedShiftHours ?? pick.totalShiftHours ?? pick.TotalShiftHours ?? 0) * 60);
                dataOverflowMinutes = netWorkingMin + downtimeMin + excludedMin - elapsedMin;
              }
            }
          }
      return (
        <div className="admin-content-section">
          <h2>🏭 Makine Grafikler</h2>
          {/* Legend Açıklama Kutusu */}
          <div style={{ background: '#f1f5f9', border: '1px solid #cbd5e1', borderRadius: 8, padding: '12px 16px', margin: '12px 0', fontSize: 13, color: '#334155', maxWidth: 720 }}>
            <div style={{ marginBottom: '6px' }}><b>Verimlilik:</b> Net Çalışma ÷ Kullanılabilir Süre × 100</div>
            <ul style={{ margin: '8px 0 0 0', padding: '0 0 0 18px' }}>
              <li><span style={{ display: 'inline-block', width: 14, height: 14, background: '#7c3aed', borderRadius: 3, marginRight: 6, verticalAlign: 'middle' }}></span> <b>Vardiya seçimi:</b> Makineye özel vardiya atanmışsa o vardiyalar kullanılır. Atama yoksa yalnızca <strong>varsayılan olarak işaretlenmiş</strong> vardiya baz alınır.</li>
              <li><span style={{ display: 'inline-block', width: 14, height: 14, background: '#0ea5e9', borderRadius: 3, marginRight: 6, verticalAlign: 'middle' }}></span> <b>Geçen Süre:</b> Seçili vardiyanın pencerelerinin toplamı (mola dahil). Tek gün canlıda devam eden vardiya şimdiye kadar; çok günlü aralıkta her günün o vardiyası ayrı toplanır (ör. 10.06 tam 480 dk + 11.06 şu ana kadar).</li>
              <li><span style={{ display: 'inline-block', width: 14, height: 14, background: '#16a34a', borderRadius: 3, marginRight: 6, verticalAlign: 'middle' }}></span> <b>Toplam Çalışma:</b> MachineSession kayıtlarının toplam süresi (makine gerçekten çalıştığı süre).</li>
              <li><span style={{ display: 'inline-block', width: 14, height: 14, background: '#ef4444', borderRadius: 3, marginRight: 6, verticalAlign: 'middle' }}></span> <b>Toplam Duruş:</b> Net plansız duruşlar; detay kartındaki kalemlerin toplamı bu değere eşittir.</li>
              <li><span style={{ display: 'inline-block', width: 14, height: 14, background: '#a78bfa', borderRadius: 3, marginRight: 6, verticalAlign: 'middle' }}></span> <b>Planlı Mola:</b> Yalnızca &quot;mola dahil değil&quot; makinelerde. Vardiya molası süresi; duruş sayılmaz. Molada çalışılırsa Toplam Çalışma&apos;ya eklenir.</li>
              <li><span style={{ display: 'inline-block', width: 14, height: 14, background: '#cbd5e1', borderRadius: 3, marginRight: 6, verticalAlign: 'middle' }}></span> <b>Vardiya molası / boş süre:</b> &quot;Mola dahil çalışma&quot; makinelerde geçen sürenin kalan kısmı (mola ve kayıtsız boşluk).</li>
              <li><span style={{ display: 'inline-block', width: 14, height: 14, background: '#f59e0b', borderRadius: 3, marginRight: 6, verticalAlign: 'middle' }}></span> <b>Mola dahil değil:</b> Yemek/çay molasındaki duruş kayıtları plansız duruş sayılmaz; planlı mola olarak ayrı gösterilir. Molada çalışılırsa Toplam Çalışma&apos;ya eklenir.</li>
              <li><span style={{ display: 'inline-block', width: 14, height: 14, background: '#6366f1', borderRadius: 3, marginRight: 6, verticalAlign: 'middle' }}></span> <b>Kullanılabilir Süre:</b> Geçen süre − &quot;mola dahil değil&quot; planlı molalar (verimlilik paydası).</li>
              <li><span style={{ display: 'inline-block', width: 14, height: 14, background: '#fbbf24', borderRadius: 3, marginRight: 6, verticalAlign: 'middle' }}></span> <b>Tanımsız Duruş:</b> Makine durmuş ama duruş sebebi henüz girilmemiş kayıtlar.</li>
              <li><span style={{ display: 'inline-block', width: 14, height: 14, background: '#94a3b8', borderRadius: 3, marginRight: 6, verticalAlign: 'middle' }}></span> <b>Makine Başlatılmadı:</b> Vardiya başında makinenin hiç başlatılmadığı süre.</li>
            </ul>
          </div>
          <div className="report-filters" style={{ marginTop: '8px', display: 'flex', gap: '8px', alignItems: 'center' }}>
            <input type="date" className="form-input" value={reportStart} onChange={(e)=>setReportStart(e.target.value)} style={{ width: '140px', padding: '6px 8px', fontSize: '13px' }} />
            <input type="date" className="form-input" value={reportEnd} onChange={(e)=>setReportEnd(e.target.value)} style={{ width: '140px', padding: '6px 8px', fontSize: '13px' }} />
            <button className="btn btn-primary" onClick={fetchReports} style={{ padding: '6px 12px', fontSize: '13px' }}>Grafikleri Güncelle</button>
          </div>
          {machineReport && machineReport.length > 0 ? (
            <div style={{ marginTop: '16px' }}>
              <div style={{ display: 'flex', gap: '8px', alignItems: 'center', marginBottom: '8px', flexWrap: 'wrap' }}>
                <div style={{ fontWeight: 600 }}>🏭 Makine Verimliliği</div>
                <select className="form-select" style={{ maxWidth: 220 }} value={machineChartMachineId} onChange={(e)=>{ setMachineChartMachineId(e.target.value); setMachineChartShiftIds([]); }}>
                  <option value="all">Tümü (ortalama)</option>
                  {machineReport.map((m:any)=> (
                    <option key={m.machineId || m.machineName} value={String(m.machineId || m.machineName)}>{m.machineName}</option>
                  ))}
                </select>
                {(() => {
                  const selectedMachineId = machineChartMachineId === 'all' ? null : Number(machineChartMachineId);
                  if (selectedMachineId === null) return null;
                  const pickForShifts = machineReport.find((x:any)=> Number(x.machineId) === selectedMachineId);
                  if (!pickForShifts) return null;
                  const chartIsLiveRange = isSingleDayLiveReport(reportStart, reportEnd);
                  const assignedIds = new Set(machineChartAssignedShifts.map((s) => s.shiftId));
                  let reportShifts = collectAvailableShiftSummaries([pickForShifts]);
                  if (assignedIds.size > 0) {
                    reportShifts = reportShifts.filter((s) => assignedIds.has(s.shiftId));
                  }
                  let shiftOptions = mergeMachineShiftOptions(reportShifts, machineChartAssignedShifts);
                  if (!shiftOptions.length) {
                    shiftOptions = resolveEffectiveAssignedShifts(
                      pickForShifts,
                      machineChartAssignedShifts,
                      shifts
                    );
                  }
                  const availableShifts = enrichShiftOptionsWithChartMetrics(
                    shiftOptions,
                    pickForShifts,
                    chartIsLiveRange,
                    shifts,
                    reportStart,
                    reportEnd
                  );
                  if (!availableShifts.length) return null;
                  return (
                    <ShiftMultiSelectDropdown
                      shifts={availableShifts}
                      selectedIds={machineChartShiftIds}
                      onChange={setMachineChartShiftIds}
                    />
                  );
                })()}
                
                {/* Uyarı: çalışma + duruş geçen süreyi aşıyorsa */}
                {dataOverflowMinutes > 5 && (
                  <div style={{
                    background: '#fff0f0',
                    border: '1px solid #ef4444',
                    color: '#b91c1c',
                    borderRadius: 12,
                    padding: '8px 18px',
                    fontWeight: 600,
                    fontSize: 15,
                    marginLeft: 16,
                    boxShadow: '0 2px 8px 0 rgba(239,68,68,0.08)'
                  }}>
                    ⚠️ Süre tutarsızlığı (+{dataOverflowMinutes} dk): net çalışma + net duruş + planlı mola geçen süreyi aşıyor. PLC/session kayıtlarını kontrol edin.
                  </div>
                )}
              </div>
              {(() => {
                // Makine seçimi: ID'ye göre bul
                const selectedMachineId = machineChartMachineId === 'all' ? null : Number(machineChartMachineId);
                const pick = selectedMachineId === null ? null : machineReport.find((x:any)=> Number(x.machineId) === selectedMachineId);
                const list = pick ? [pick] : machineReport;
                const isLiveRange = isSingleDayLiveReport(reportStart, reportEnd);
                const shiftFiltered = getMachineChartMetrics(
                  list,
                  machineChartShiftIds,
                  machineChartAssignedShifts,
                  isLiveRange,
                  shifts,
                  reportStart,
                  reportEnd
                );
                const usingDefaultShiftScope = machineChartShiftIds.length === 0 && !!shiftFiltered;
                const avg = (arr:number[]) => (arr.length ? arr.reduce((a,c)=> a+Number(c||0),0)/arr.length : 0);

                // BreakdownDetails üzerinden kategorileri ayır - Geliştirilmiş normalize fonksiyonu
                const norm = (s:string)=> {
                  if (!s) return '';
                  return s.toLowerCase()
                    .replace(/ı/g,'i')
                    .replace(/ğ/g,'g')
                    .replace(/ü/g,'u')
                    .replace(/ş/g,'s')
                    .replace(/ö/g,'o')
                    .replace(/ç/g,'c')
                    .replace(/\s+/g, '') // Boşlukları kaldır
                    .trim();
                };
                // --- TÜM DİLİMLER breakdownDetails ÜZERİNDEN ---
                // Tüm breakdownDetails'ı topla ve kategorilere ayır
                const sumByReason = (label:string, useNet = false) => {
                  const allBreakdown = useNet
                    ? (shiftFiltered
                      ? (shiftFiltered.netBreakdownDetails || [])
                      : list.flatMap((r:any) => (r.netBreakdownDetails || r.NetBreakdownDetails || [])))
                    : (shiftFiltered
                      ? shiftFiltered.breakdownDetails
                      : list.flatMap((r:any) => (r.breakdownDetails || r.BreakdownDetails || [])));
                  const normLabel = norm(label);
                  return allBreakdown
                    .filter((d:any) => norm(d.reason||d.Reason) === normLabel)
                    .reduce((acc:number, d:any) => acc + Number(d.durationHours || d.DurationHours || 0), 0);
                };
                let arizaHours = sumByReason('Makine Arızası');
                let iplikHours = sumByReason('İplik Değişimi');
                let operatorBreakHours = sumByReason('Operatör Molası');
                let uretimPlaniDegisikligiHours = sumByReason('Üretim Planı Değişikliği');
                let urunDegisimiHours = sumByReason('Ürün Değişimi');
                let elyafSarmaHours = sumByReason('Elyaf Sarma');
                let tikanmaHours = sumByReason('Tıkanma');
                let tanimsizHours = sumByReason('Tanımsız Duruş');
                const netArizaHours = sumByReason('Makine Arızası', true);
                const netIplikHours = sumByReason('İplik Değişimi', true);
                const netOperatorBreakHours = sumByReason('Operatör Molası', true);
                const netUretimPlaniDegisikligiHours = sumByReason('Üretim Planı Değişikliği', true);
                const netUrunDegisimiHours = sumByReason('Ürün Değişimi', true);
                const netElyafSarmaHours = sumByReason('Elyaf Sarma', true);
                const netTikanmaHours = sumByReason('Tıkanma', true);
                const netTanimsizHours = sumByReason('Tanımsız Duruş', true);

                const avgEffPercent = list.length ? (list.reduce((a:number,c:any)=> a + Number(c.efficiencyPercent||0), 0) / list.length) : 0;
                // Use backend values only for averages
                let totalShiftHours = avg(list.map((r:any)=> Number(r.totalShiftHours || r.TotalShiftHours || 0)));
                const etkinCalisma = avg(list.map((r:any)=> Number(r.operatingHours || 0)));
                let makineBaslatilmadiHours = avg(list.map((r:any)=> Number(r.makineBaslatilmadiHours || 0)));
                let excludedBreakHours = avg(list.map((r:any)=> Number(r.excludedBreakHours || r.ExcludedBreakHours || 0)));
                const breakdownTotal = arizaHours + iplikHours + operatorBreakHours + tanimsizHours + urunDegisimiHours + uretimPlaniDegisikligiHours + elyafSarmaHours + tikanmaHours;
                let grossOperatingHours = avg(list.map((r:any)=> Number(r.operatingHours || 0)));
                const now = new Date(nowTick);
                const getElapsedShiftHours = () => {
                  if (shiftStatus.shiftStart == null || shiftStatus.shiftEnd == null) return 0;
                  const start = Number(shiftStatus.shiftStart);
                  const end = Number(shiftStatus.shiftEnd);
                  const currentHour = now.getHours() + (now.getMinutes() / 60) + (now.getSeconds() / 3600);
                  let elapsed = 0;
                  if (start < end) {
                    if (currentHour <= start) elapsed = 0;
                    else if (currentHour >= end) elapsed = end - start;
                    else elapsed = currentHour - start;
                  } else {
                    const wrappedCurrent = currentHour < start ? currentHour + 24 : currentHour;
                    const wrappedEnd = end + 24;
                    if (wrappedCurrent <= start) elapsed = 0;
                    else if (wrappedCurrent >= wrappedEnd) elapsed = wrappedEnd - start;
                    else elapsed = wrappedCurrent - start;
                  }
                  return Math.max(0, elapsed);
                };
                const elapsedFromBackend = avg(list.map((r:any) => Number(r.elapsedShiftHours || r.ElapsedShiftHours || 0)));
                let elapsedShiftHours = isLiveRange
                  ? (elapsedFromBackend > 0 ? elapsedFromBackend : getElapsedShiftHours())
                  : totalShiftHours;
                const selectedShiftLabel = shiftFiltered?.shiftLabel || '';
                const liveShiftName = pick?.currentShiftName || pick?.CurrentShiftName || '';
                const currentShiftName = machineChartShiftIds.length > 0 || usingDefaultShiftScope
                  ? (shiftFiltered?.shiftLabel || selectedShiftLabel || liveShiftName)
                  : liveShiftName;

                if (shiftFiltered) {
                  grossOperatingHours = shiftFiltered.operatingHours;
                  elapsedShiftHours = shiftFiltered.shiftHours;
                  makineBaslatilmadiHours = shiftFiltered.makineBaslatilmadiHours;
                  excludedBreakHours = shiftFiltered.excludedBreakHours;
                }

                const referenceHours = elapsedShiftHours;
                const operatingMinutes = Math.max(0, Math.round(grossOperatingHours * 60));
                const referenceMinutes = Math.max(0, Math.round(referenceHours * 60));
                const backendEfficiencyPercent = pick
                  ? Number(pick.currentEfficiencyPercent ?? pick.CurrentEfficiencyPercent ?? pick.efficiencyPercent ?? pick.EfficiencyPercent ?? 0)
                  : avgEffPercent;
                const netWorkingHours = shiftFiltered
                  ? shiftFiltered.workingHours
                  : avg(list.map((r:any) => Number(r.effectiveHours ?? r.EffectiveHours ?? r.operatingHours ?? r.OperatingHours ?? 0)));
                const netAvailableHours = shiftFiltered
                  ? (shiftFiltered.excludedBreakHours > 0
                    ? shiftFiltered.availableHours
                    : shiftFiltered.shiftHours)
                  : avg(list.map((r:any) => {
                    const elapsed = Number(r.elapsedShiftHours ?? r.ElapsedShiftHours ?? r.totalShiftHours ?? r.TotalShiftHours ?? 0);
                    const excluded = Number(r.excludedBreakHours ?? r.ExcludedBreakHours ?? 0);
                    const backendAvail = Number(r.availableHours ?? r.AvailableHours ?? 0);
                    return backendAvail > 0 ? backendAvail : Math.max(0, elapsed - excluded);
                  }));
                const grossWorkHours = shiftFiltered
                  ? shiftFiltered.operatingHours
                  : avg(list.map((r:any) => Number(r.operatingHours ?? r.OperatingHours ?? 0)));
                const chartTimeEfficiencyPercent = netAvailableHours > 0 && grossWorkHours > 0
                  ? (grossWorkHours / netAvailableHours) * 100
                  : backendEfficiencyPercent;

                const cappedBreakdownHours = shiftFiltered
                  ? Math.max(0, shiftFiltered.breakdownHours)
                  : avg(list.map((r:any) => Number(r.breakdownHours ?? r.BreakdownHours ?? 0)));
                const rawDowntimeHours = cappedBreakdownHours + makineBaslatilmadiHours;
                const toplamDurus = rawDowntimeHours;

                console.log('[Machine Chart Calc]', {
                  machine: pick?.machineName || 'all',
                  tanimsizHours,
                  breakdownTotal,
                  makineBaslatilmadiHours,
                  excludedBreakHours,
                  grossOperatingHours,
                  operatingMinutes,
                  referenceHours,
                  etkinCalisma,
                  toplamDurus,
                  avgEffPercent,
                  chartTimeEfficiencyPercent,
                  selectedEfficiencyPercent: pick?.efficiencyPercent,
                  currentEfficiencyPercent: pick?.currentEfficiencyPercent,
                  fullShiftEfficiencyPercent: pick?.fullShiftEfficiencyPercent,
                });
                const size = 240;
                const stroke = 22;
                const radius = (size - stroke) / 2;

                const fmtHM = (h:number) => `${Math.max(0, Math.round(Number(h || 0) * 60))} dk`;
                const fmtHMm = (min:number) => `${Math.max(0, Math.round(Number(min || 0)))} dk`;

                // --- breakdownDetails + Toplam Çalışma + Mola Süresi ---
                const reasonColorsRaw: Record<string, string> = {
                  'Makine Arızası': '#ef4444',
                  'İplik Değişimi': '#b72dc9',
                  'Tanımsız Duruş': '#fbbf24',
                  'Operatör Molası': '#2d6ec9',
                  'Üretim Planı Değişikliği': '#0a020b',
                  'Makine Başlatılmadı': '#94a3b8',
                  'Planlı Mola': '#a78bfa',
                  'Toplam Çalışma': '#16a34a',
                  'Ürün Değişimi': '#f59e42',
                  'Elyaf Sarma': '#5e094b',
                  'Tıkanma': '#f51313',
                };
                // Normalize anahtarlarla renk tablosu oluştur
                const reasonColors: Record<string, string> = {};
                Object.keys(reasonColorsRaw).forEach(key => {
                  reasonColors[norm(key)] = reasonColorsRaw[key];
                });

                // Makinenin grup adını bul
                let groupName = '';
                if (pick && (pick.groupName || pick.GroupName)) {
                  groupName = (pick.groupName || pick.GroupName || '').toString();
                } else if (pick && pick.machineName && pick.machineName.toLowerCase().includes('nsc')) {
                  groupName = 'NSC';
                }
                const isNSC = groupName.toLowerCase().includes('nsc');

                // NSC makineleri için NSC'ye özel ve standart sebepler
                const nscReasonLabels = [
                  'Makine Arızası',
                  'İplik Değişimi',
                  'Üretim Planı Değişikliği',
                  'Operatör Molası',
                  'Ürün Değişimi',
                  'Tıkanma',
                  'Elyaf Sarma',
                  'Tanımsız Duruş',
                  'Makine Başlatılmadı',
                  'Planlı Mola',
                  'Çalışma',
                ];
                // Diğer makineler için sadece standart sebepler
                const stdReasonLabels = [
                  'Makine Arızası',
                  'İplik Değişimi',
                  'Üretim Planı Değişikliği',
                  'Operatör Molası',
                  'Tanımsız Duruş',
                  'Makine Başlatılmadı',
                  'Planlı Mola',
                  'Çalışma',
                ];
                const allowedLabels = isNSC ? nscReasonLabels : stdReasonLabels;

                // Pie chart ve legend için her kategoriye karşılık dakika bazında değerler
                // Backend'den gelen tüm değerler saat cinsinden, pie chart ve legend için dakika cinsine çevrilir
                const downtimeLegendDefs = [
                  { color: reasonColors[norm('Makine Arızası')], label: 'Makine Arızası', rawMinutes: Math.round(arizaHours * 60) },
                  { color: reasonColors[norm('İplik Değişimi')], label: 'İplik Değişimi', rawMinutes: Math.round(iplikHours * 60) },
                  { color: reasonColors[norm('Operatör Molası')], label: 'Operatör Molası', rawMinutes: Math.round(operatorBreakHours * 60) },
                  { color: reasonColors[norm('Üretim Planı Değişikliği')], label: 'Üretim Planı Değişikliği', rawMinutes: Math.round(uretimPlaniDegisikligiHours * 60) },
                  isNSC ? { color: reasonColors[norm('Ürün Değişimi')], label: 'Ürün Değişimi', rawMinutes: Math.round(urunDegisimiHours * 60) } : null,
                  isNSC ? { color: reasonColors[norm('Elyaf Sarma')], label: 'Elyaf Sarma', rawMinutes: Math.round(elyafSarmaHours * 60) } : null,
                  isNSC ? { color: reasonColors[norm('Tıkanma')], label: 'Tıkanma', rawMinutes: Math.round(tikanmaHours * 60) } : null,
                  { color: reasonColors[norm('Tanımsız Duruş')], label: 'Tanımsız Duruş', rawMinutes: Math.round(tanimsizHours * 60) },
                  { color: reasonColors[norm('Makine Başlatılmadı')], label: 'Makine Başlatılmadı', rawMinutes: Math.round(makineBaslatilmadiHours * 60) },
                ].filter(Boolean).filter((item) => allowedLabels.includes(item!.label)) as { color: string; label: string; rawMinutes: number }[];

                const netDowntimeLegendDefs = [
                  { color: reasonColors[norm('Makine Arızası')], label: 'Makine Arızası', rawMinutes: Math.round(netArizaHours * 60), overlapMinutes: Math.max(0, Math.round((arizaHours - netArizaHours) * 60)) },
                  { color: reasonColors[norm('İplik Değişimi')], label: 'İplik Değişimi', rawMinutes: Math.round(netIplikHours * 60), overlapMinutes: Math.max(0, Math.round((iplikHours - netIplikHours) * 60)) },
                  { color: reasonColors[norm('Operatör Molası')], label: 'Operatör Molası', rawMinutes: Math.round(netOperatorBreakHours * 60), overlapMinutes: Math.max(0, Math.round((operatorBreakHours - netOperatorBreakHours) * 60)) },
                  { color: reasonColors[norm('Üretim Planı Değişikliği')], label: 'Üretim Planı Değişikliği', rawMinutes: Math.round(netUretimPlaniDegisikligiHours * 60), overlapMinutes: Math.max(0, Math.round((uretimPlaniDegisikligiHours - netUretimPlaniDegisikligiHours) * 60)) },
                  isNSC ? { color: reasonColors[norm('Ürün Değişimi')], label: 'Ürün Değişimi', rawMinutes: Math.round(netUrunDegisimiHours * 60), overlapMinutes: Math.max(0, Math.round((urunDegisimiHours - netUrunDegisimiHours) * 60)) } : null,
                  isNSC ? { color: reasonColors[norm('Elyaf Sarma')], label: 'Elyaf Sarma', rawMinutes: Math.round(netElyafSarmaHours * 60), overlapMinutes: Math.max(0, Math.round((elyafSarmaHours - netElyafSarmaHours) * 60)) } : null,
                  isNSC ? { color: reasonColors[norm('Tıkanma')], label: 'Tıkanma', rawMinutes: Math.round(netTikanmaHours * 60), overlapMinutes: Math.max(0, Math.round((tikanmaHours - netTikanmaHours) * 60)) } : null,
                  { color: reasonColors[norm('Tanımsız Duruş')], label: 'Tanımsız Duruş', rawMinutes: Math.round(netTanimsizHours * 60), overlapMinutes: Math.max(0, Math.round((tanimsizHours - netTanimsizHours) * 60)) },
                  { color: reasonColors[norm('Makine Başlatılmadı')], label: 'Makine Başlatılmadı', rawMinutes: Math.round(makineBaslatilmadiHours * 60), overlapMinutes: 0 },
                ].filter(Boolean).filter((item) => allowedLabels.includes(item!.label)) as { color: string; label: string; rawMinutes: number; overlapMinutes: number }[];

                const totalDowntimeMinutes = Math.max(0, Math.round(rawDowntimeHours * 60));
                const excludedBreakMinutes = Math.max(0, Math.round(excludedBreakHours * 60));
                const availableMinutes = Math.max(0, Math.round(netAvailableHours * 60));
                const planliMolaDrilldownItems = excludedBreakMinutes > 0
                  ? [{
                      key: 'excluded',
                      label: 'Planlı Mola',
                      minutes: excludedBreakMinutes,
                      note: 'duruşa dahil değil',
                    }]
                  : [];
                const elapsedMinutesForGap = Math.max(0, Math.round(referenceHours * 60));
                const idleGapMinutes = Math.max(
                  0,
                  elapsedMinutesForGap - operatingMinutes - totalDowntimeMinutes - excludedBreakMinutes
                );
                const idleGapDrilldownItems = excludedBreakMinutes === 0 && idleGapMinutes > 0
                  ? [{
                      key: 'idle-gap',
                      label: 'Vardiya molası / boş süre',
                      minutes: idleGapMinutes,
                      note: 'duruşa dahil değil',
                    }]
                  : [];

                const useNetPieDowntime = excludedBreakHours > 0;
                const pieDowntimeSource = useNetPieDowntime
                  ? netDowntimeLegendDefs.map((item) => ({
                      color: item.color,
                      label: item.label,
                      rawMinutes: item.rawMinutes,
                    }))
                  : downtimeLegendDefs;

                const pieLegendItems = [
                  {
                    color: reasonColors[norm('Toplam Çalışma')],
                    label: 'Çalışma',
                    value: operatingMinutes,
                    rawValue: operatingMinutes,
                  },
                  ...pieDowntimeSource.map((item) => ({
                    color: item.color,
                    label: item.label,
                    value: item.rawMinutes,
                    rawValue: item.rawMinutes,
                  })),
                ].filter((item) => item.value > 0 || item.label === 'Çalışma');
                const totalPieMin = pieLegendItems.reduce((a, c) => a + Number(c.value || 0), 0) || referenceMinutes;

                let pieArcAngle = 0;
                const pieArcs = pieLegendItems.map((item) => {
                  const angle = totalPieMin ? (item.value / totalPieMin) * 360 : 0;
                  const arc = { start: pieArcAngle, end: pieArcAngle + angle, color: item.color, label: item.label, value: item.value };
                  pieArcAngle += angle;
                  return arc;
                });

                const draftSpecs = pieArcs
                  .filter((arc) => arc.end > arc.start && arc.value > 0)
                  .map((arc) => {
                    const midAngle = arc.start + (arc.end - arc.start) / 2;
                    const box = estimateMachineChartCalloutBox(arc.label, arc.value);
                    return {
                      side: getCalloutQuadrant(midAngle),
                      midAngle,
                      value: arc.value,
                      boxWidth: box.boxWidth,
                      boxHeight: box.boxHeight,
                    } as Pick<MachineChartCalloutSpec, 'side' | 'midAngle' | 'value' | 'boxWidth' | 'boxHeight'>;
                  });
                rebalanceCalloutSides(draftSpecs as MachineChartCalloutSpec[], 4);
                const calloutPad = estimateRequiredCalloutPadding(
                  draftSpecs as MachineChartCalloutSpec[],
                  radius,
                  stroke,
                  size
                );
                const svgWidth = calloutPad.left + size + calloutPad.right;
                const svgHeight = calloutPad.top + size + calloutPad.bottom;
                const chartCx = calloutPad.left + size / 2;
                const chartCy = calloutPad.top + size / 2;
                const pieCallouts = buildMachineChartCallouts(
                  pieArcs,
                  chartCx,
                  chartCy,
                  radius,
                  stroke,
                  totalPieMin
                );

                const vardiyaVerimliligi = chartTimeEfficiencyPercent;
                const gosterilecekVerimlilik = chartTimeEfficiencyPercent;
                const chartCenterTitle = shiftFiltered
                  ? shiftFiltered.shiftLabel
                  : isLiveRange
                    ? 'Canlı Verimlilik'
                    : 'Vardiya Verimliliği';
                const effectiveAssignedCount = resolveEffectiveAssignedShifts(
                  pick || list[0] || {},
                  machineChartAssignedShifts,
                  shifts
                ).length;
                const multiDayReport = isMultiDayReport(reportStart, reportEnd);
                const chartCenterSubtitle = shiftFiltered
                  ? (multiDayReport
                    ? `${shiftFiltered.windowCount} vardiya penceresi`
                    : usingDefaultShiftScope && isLiveRange
                      ? (effectiveAssignedCount === 1 ? 'Günlük vardiya' : 'Aktif vardiya')
                      : usingDefaultShiftScope && effectiveAssignedCount === 1
                        ? 'Günlük'
                        : `${shiftFiltered.windowCount} vardiya`)
                  : isLiveRange
                    ? 'Aktif vardiya'
                    : 'Rapor ortalaması';
                const netBreakdownSource = shiftFiltered
                  ? (shiftFiltered.netBreakdownDetails || [])
                  : list.flatMap((r:any) => (r.netBreakdownDetails || r.NetBreakdownDetails || []));
                const hasNetBreakdownData = netBreakdownSource.length > 0;
                const downtimeDrilldownItems = (hasNetBreakdownData
                  ? netDowntimeLegendDefs
                  : downtimeLegendDefs.map((item) => ({ ...item, overlapMinutes: 0 }))
                ).filter((item) => item.rawMinutes > 0);
                const hasDowntimeCardContent = downtimeDrilldownItems.length > 0
                  || planliMolaDrilldownItems.length > 0
                  || idleGapDrilldownItems.length > 0;
                const chartPieSubtitle = !useNetPieDowntime && downtimeLegendDefs.some((item) => item.rawMinutes > 0)
                  ? `${chartCenterSubtitle} · Pasta brüt`
                  : chartCenterSubtitle;

                return (
                  <div className="machine-efficiency-layout">

                    {/* Pie chart ve legend sol tarafta */}
                    <div className="machine-efficiency-chart">
                      <svg width={svgWidth} height={svgHeight} viewBox={`0 0 ${svgWidth} ${svgHeight}`} className="machine-efficiency-chart-svg">
                        <circle cx={chartCx} cy={chartCy} r={radius} stroke="#e5e7eb" strokeWidth={stroke} fill="none" />
                        {(() => {
                          const createArc = (startAngle: number, endAngle: number, color: string, label: string, value: number) => {
                            if (endAngle <= startAngle) return null;
                            if (endAngle - startAngle >= 359.9) {
                              return (
                                <circle key={color} cx={chartCx} cy={chartCy} r={radius} stroke={color} strokeWidth={stroke} fill="none" />
                              );
                            }
                            const start = polarToCartesian(chartCx, chartCy, radius, endAngle);
                            const end = polarToCartesian(chartCx, chartCy, radius, startAngle);
                            const largeArcFlag = endAngle - startAngle <= 180 ? "0" : "1";
                            const d = [
                              "M", start.x, start.y,
                              "A", radius, radius, 0, largeArcFlag, 0, end.x, end.y
                            ].join(" ");
                            return (
                              <path key={`${color}-${startAngle}`} d={d} stroke={color} strokeWidth={stroke} fill="none" />
                            );
                          };

                          const renderCalloutShape = (spec: MachineChartCalloutSpec) => {
                            const bounds = getCalloutBounds(spec);
                            const boxY = spec.labelY - spec.boxHeight / 2;
                            let linePoints = '';

                            if (spec.side === 'right') {
                              linePoints = [
                                `${spec.arcPoint.x},${spec.arcPoint.y}`,
                                `${spec.spineX},${spec.arcPoint.y}`,
                                `${spec.spineX},${spec.labelY}`,
                                `${bounds.left},${spec.labelY}`,
                              ].join(' ');
                            } else if (spec.side === 'left') {
                              linePoints = [
                                `${spec.arcPoint.x},${spec.arcPoint.y}`,
                                `${spec.spineX},${spec.arcPoint.y}`,
                                `${spec.spineX},${spec.labelY}`,
                                `${bounds.right},${spec.labelY}`,
                              ].join(' ');
                            } else if (spec.side === 'top') {
                              linePoints = [
                                `${spec.arcPoint.x},${spec.arcPoint.y}`,
                                `${spec.arcPoint.x},${spec.spineY}`,
                                `${spec.labelX},${spec.spineY}`,
                                `${spec.labelX},${bounds.bottom}`,
                              ].join(' ');
                            } else {
                              linePoints = [
                                `${spec.arcPoint.x},${spec.arcPoint.y}`,
                                `${spec.arcPoint.x},${spec.spineY}`,
                                `${spec.labelX},${spec.spineY}`,
                                `${spec.labelX},${bounds.top}`,
                              ].join(' ');
                            }

                            return (
                              <g key={`callout-shape-${spec.label}-${spec.startAngle}`} className="machine-efficiency-callout">
                                <polyline
                                  points={linePoints}
                                  fill="none"
                                  stroke={spec.color}
                                  strokeWidth={1.4}
                                  opacity={0.9}
                                />
                                <circle cx={spec.arcPoint.x} cy={spec.arcPoint.y} r={2.5} fill={spec.color} />
                                <rect
                                  x={bounds.left}
                                  y={boxY}
                                  width={spec.boxWidth}
                                  height={spec.boxHeight}
                                  rx={5}
                                  className="machine-efficiency-callout-bg"
                                />
                              </g>
                            );
                          };

                          const renderCalloutLabel = (spec: MachineChartCalloutSpec, index: number) => {
                            const bounds = getCalloutBounds(spec);
                            const textX = bounds.left + 7;
                            const boxX = bounds.left;
                            const boxY = bounds.top;
                            const clipId = `machine-callout-clip-${index}`;

                            return (
                              <g key={`callout-label-${spec.label}-${spec.startAngle}`}>
                                <defs>
                                  <clipPath id={clipId}>
                                    <rect x={boxX} y={boxY} width={spec.boxWidth} height={spec.boxHeight} rx={5} />
                                  </clipPath>
                                </defs>
                                <text
                                  x={textX}
                                  y={spec.labelY}
                                  textAnchor="start"
                                  dominantBaseline="middle"
                                  className="machine-efficiency-callout-label"
                                  clipPath={`url(#${clipId})`}
                                >
                                  <tspan x={textX} dy="-0.55em">{spec.shortLabel}</tspan>
                                  <tspan x={textX} dy="1.15em" className="machine-efficiency-callout-value">
                                    {spec.valueText}
                                  </tspan>
                                </text>
                              </g>
                            );
                          };

                          if (totalPieMin <= 0) {
                            return <circle cx={chartCx} cy={chartCy} r={radius} stroke="#e5e7eb" strokeWidth={stroke} fill="none" />;
                          }

                          return (
                            <>
                              {pieArcs.map((arc) => createArc(arc.start, arc.end, arc.color, arc.label, arc.value))}
                              {[...pieCallouts]
                                .sort((a, b) => {
                                  const order: Record<CalloutSide, number> = { right: 0, left: 1, top: 2, bottom: 3 };
                                  return order[a.side] - order[b.side];
                                })
                                .map((spec) => renderCalloutShape(spec))}
                              {pieCallouts.map((spec, index) => renderCalloutLabel(spec, index))}
                            </>
                          );
                        })()}
                        <circle cx={chartCx} cy={chartCy} r={Math.max(0, radius - stroke / 2)} fill="#ffffff" />
                        <foreignObject
                          x={chartCx - (size - stroke * 2) / 2}
                          y={chartCy - 40}
                          width={size - stroke * 2}
                          height={80}
                        >
                          <div className="machine-efficiency-chart-center">
                            <div className="machine-efficiency-chart-percent">
                              %{gosterilecekVerimlilik.toFixed(1)}
                            </div>
                            <div className="machine-efficiency-chart-title">{chartCenterTitle}</div>
                            <div className="machine-efficiency-chart-subtitle">{chartPieSubtitle}</div>
                          </div>
                        </foreignObject>
                      </svg>
                    </div>

                    {/* Sağda kutular alt alta ve daha şık */}
                    {/* <div style={{ display: 'flex', flexDirection: 'column', gap: '18px', minWidth: 260, marginLeft: 0 }}>
                      <div style={{ background: '#f8fafc', border: '1px solid #e2e8f0', borderRadius: 16, padding: '24px 28px', boxShadow: '0 2px 12px 0 rgba(16,30,54,0.04)' }}>
                        <div style={{ fontWeight: 700, fontSize: 18, marginBottom: 12, color: '#374151', letterSpacing: '-0.5px' }}>Toplam Duruş Süresi</div>
                        <div style={{ fontSize: 34, fontWeight: 800, color: '#ef4444', marginBottom: 6, letterSpacing: '-1px' }}>
                          {fmtHMm(Math.round(toplamDurus * 60))}
                        </div>
                        <div style={{ fontSize: 14, color: '#64748b', fontWeight: 500 }}>Tüm duruşların toplamı</div>
                      </div>
                      <div style={{ background: '#f8fafc', border: '1px solid #e2e8f0', borderRadius: 16, padding: '24px 28px', boxShadow: '0 2px 12px 0 rgba(16,30,54,0.04)' }}>
                        <div style={{ fontWeight: 700, fontSize: 18, marginBottom: 12, color: '#374151', letterSpacing: '-0.5px' }}>Toplam Çalışma Süresi</div>
                        <div style={{ fontSize: 34, fontWeight: 800, color: '#19ad2d', marginBottom: 6, letterSpacing: '-1px' }}>
                          {fmtHMm(Math.round(operatingHours * 60))}
                        </div>
                        <div style={{ fontSize: 14, color: '#64748b', fontWeight: 500 }}>Makinenin gerçekten çalıştığı toplam süre</div>
                      </div>
                    </div> */}
                    
                    
                    <div className="machine-efficiency-stats">
                      {pick && (() => {
                        const isRunningNow = Boolean(pick.isRunning ?? pick.IsRunning);
                        const liveLabel = (pick.liveStatusLabel ?? pick.LiveStatusLabel ?? (isRunningNow ? 'Çalışıyor' : 'Duruyor')) as string;
                        const sinceRaw = pick.liveStatusSince ?? pick.LiveStatusSince;
                        const sinceText = sinceRaw
                          ? new Date(sinceRaw).toLocaleTimeString('tr-TR', { hour: '2-digit', minute: '2-digit' })
                          : null;
                        const durationMin = sinceRaw
                          ? Math.max(0, Math.round((nowTick - new Date(sinceRaw).getTime()) / 60000))
                          : null;
                        return (
                          <div className={`machine-live-status ${isRunningNow ? 'machine-live-status--running' : 'machine-live-status--stopped'}`}>
                            <span className="machine-live-status-dot" aria-hidden="true" />
                            <div className="machine-live-status-text">
                              <strong>{isRunningNow ? 'Çalışıyor' : 'Duruyor'}</strong>
                              {!isRunningNow && liveLabel && liveLabel !== 'Duruyor' && (
                                <span className="machine-live-status-detail"> — {liveLabel}</span>
                              )}
                              {sinceText && durationMin != null && (
                                <span className="machine-live-status-since">
                                  {' '}({sinceText}&apos;den beri, {durationMin} dk)
                                </span>
                              )}
                            </div>
                          </div>
                        );
                      })()}
                      {isLiveRange && currentShiftName && (
                        <div style={{ display:'flex', alignItems:'center', gap:'8px' }}>
                          <span style={{ fontSize: '18px', color:'#7c3aed' }}>&rarr;</span>
                          <span style={{ fontSize: '14px', fontWeight: '600' }}>
                            {machineChartShiftIds.length > 0 ? 'Seçili Vardiya' : 'Aktif Vardiya'}: <strong>{currentShiftName}</strong>
                          </span>
                        </div>
                      )}
                      <div style={{ display:'flex', alignItems:'center', gap:'8px' }}>
                        <span style={{ width:16, height:16, background:'#0ea5e9', display:'inline-block', borderRadius:3 }}></span>
                        <span style={{ fontSize: '18px', color:'#0ea5e9' }}>&rarr;</span>
                        <span style={{ fontSize: '14px', fontWeight: '600' }}>
                          Geçen Süre (dk): <strong>{fmtHM(elapsedShiftHours)}</strong>
                        </span>
                      </div>
                      <div style={{ height: '3px', background: '#cbd5e1', borderRadius: 999, margin: '2px 0 6px 0' }}></div>
                      {excludedBreakHours > 0 && (
                        <div style={{ display:'flex', alignItems:'center', gap:'8px' }}>
                          <span title="Verimlilik paydası: geçen süre − mola dahil değil planlı molalar" style={{ width:16, height:16, background:'#6366f1', display:'inline-block', borderRadius:3, cursor:'help' }}></span>
                          <span style={{ fontSize: '18px', color:'#6366f1' }}>&rarr;</span>
                          <span style={{ fontSize: '14px', fontWeight: '600' }}>
                            Kullanılabilir Süre (dk): <strong>{fmtHMm(availableMinutes)}</strong>
                          </span>
                        </div>
                      )}
                      <div style={{ display:'flex', alignItems:'center', gap:'8px' }}>
                        <span title="MachineSession kayıtlarının toplam süresi" style={{ width:16, height:16, background:'#16a34a', display:'inline-block', borderRadius:3, cursor:'help' }}></span>
                        <span style={{ fontSize: '18px', color:'#16a34a' }}>&rarr;</span>
                        <span style={{ fontSize: '14px', fontWeight: '600' }}>Toplam Çalışma (dk): <strong>{fmtHMm(operatingMinutes)}</strong></span>
                      </div>
                      {/* <div style={{ display:'flex', alignItems:'center', gap:'8px' }}>
                        <span title={gosterilecekVerimlilikLabel} style={{ width:16, height:16, background:'#8b5cf6', display:'inline-block', borderRadius:3, cursor:'help' }}></span>
                        <span style={{ fontSize: '18px', color:'#8b5cf6' }}>&rarr;</span>
                        <span style={{ fontSize: '14px', fontWeight: '600' }}>
                          {gosterilecekVerimlilikLabel}: <strong>%{gosterilecekVerimlilik.toFixed(1)}</strong>
                        </span>
                      </div> */}
                      <button
                        className="machine-downtime-toggle"
                        type="button"
                        onMouseDown={(e) => e.preventDefault()}
                        onClick={() => setShowDowntimeDrilldown(prev => !prev)}
                        style={{
                          background:'transparent',
                          border:'none',
                          color:'#7f1d1d',
                          fontWeight:700
                        }}
                      >
                        <span title="Net plansız duruş toplamı (verimlilik için)" style={{ width:16, height:16, background:'#ef4444', display:'inline-block', borderRadius:3, cursor:'help' }}></span>
                        <span style={{ fontSize: '18px', color:'#ef4444' }}>&rarr;</span>
                        <span style={{ fontSize: '14px', color:'#7f1d1d' }}>Toplam Duruş: <strong style={{ color:'#991b1b' }}>{fmtHMm(totalDowntimeMinutes)}</strong> {showDowntimeDrilldown ? '▲' : '▼'}</span>
                      </button>
                      {showDowntimeDrilldown && hasDowntimeCardContent && (
                        <div className="machine-downtime-card">
                          {downtimeDrilldownItems.length > 0 && (
                            <div className="machine-downtime-card-section">
                              <div className="machine-downtime-card-title">Plansız duruşlar (net)</div>
                              {downtimeDrilldownItems.map((item, i:number) => (
                                <div key={i} className="machine-downtime-card-row">
                                  <span title={item.label} className="machine-downtime-card-swatch" style={{ background: item.color }}></span>
                                  <span className="machine-downtime-card-label">
                                    {item.label}: <strong>{fmtHMm(item.rawMinutes)}</strong>
                                    {item.overlapMinutes > 0 && (
                                      <span className="machine-downtime-card-note">({item.overlapMinutes} dk planlı mola ile çakıştı, duruştan düşüldü)</span>
                                    )}
                                  </span>
                                </div>
                              ))}
                            </div>
                          )}
                          {planliMolaDrilldownItems.length > 0 && (
                            <div className={`machine-downtime-card-section${downtimeDrilldownItems.length > 0 ? ' machine-downtime-card-section--divider' : ''}`}>
                              <div className="machine-downtime-card-title">Planlı mola</div>
                              {planliMolaDrilldownItems.map((item) => (
                                <div key={item.key} className="machine-downtime-card-row">
                                  <span title={item.label} className="machine-downtime-card-swatch" style={{ background: reasonColors[norm('Planlı Mola')] }}></span>
                                  <span className="machine-downtime-card-label">
                                    {item.label}: <strong>{fmtHMm(item.minutes)}</strong>
                                    <span className="machine-downtime-card-note">({item.note})</span>
                                  </span>
                                </div>
                              ))}
                            </div>
                          )}
                          {idleGapDrilldownItems.length > 0 && (
                            <div className={`machine-downtime-card-section${(downtimeDrilldownItems.length > 0 || planliMolaDrilldownItems.length > 0) ? ' machine-downtime-card-section--divider' : ''}`}>
                              <div className="machine-downtime-card-title">Kayıtsız süre</div>
                              {idleGapDrilldownItems.map((item) => (
                                <div key={item.key} className="machine-downtime-card-row">
                                  <span title={item.label} className="machine-downtime-card-swatch" style={{ background: '#cbd5e1' }}></span>
                                  <span className="machine-downtime-card-label">
                                    {item.label}: <strong>{fmtHMm(item.minutes)}</strong>
                                    <span className="machine-downtime-card-note">({item.note})</span>
                                  </span>
                                </div>
                              ))}
                            </div>
                          )}
                        </div>
                      )}
                      {/* {totalShiftHours <= 0 && (
                        <div style={{ display:'flex', alignItems:'center', gap:'8px', marginTop: '4px', paddingTop: '8px', borderTop: '1px solid #e5e7eb' }}>
                          <span style={{ width:16, height:16, background:'#2563eb', display:'inline-block', borderRadius:3 }}></span>
                          <span style={{ fontSize: '18px', color:'#2563eb' }}>&rarr;</span>
                          <span style={{ fontSize: '14px', fontWeight: '600' }}>Vardiya Süresi (Rapor): <strong>{fmtHM(totalShiftHours)}</strong></span>
                        </div>
                      )} */}
                    </div>
                    {/* Seçili makine için ham event listesi */}
                    {(() => {
                      if (!pick) return null;
                      const fmtHMm = (iso:string) => { const d=new Date(iso); const hh=String(d.getHours()).padStart(2,'0'); const mm=String(d.getMinutes()).padStart(2,'0'); return `${hh}:${mm}`; };
                      const reasonOf = (ev:any) => (ev.reason ?? ev.Reason ?? '-') as string;
                      const durMin = (ev:any) => {
                        const s = new Date(ev.startTime ?? ev.StartTime).getTime();
                        const e = (ev.endTime ?? ev.EndTime) ? new Date(ev.endTime ?? ev.EndTime).getTime() : Date.now();
                        return Math.max(0, Math.round((e - s) / 60000));
                      };
                      const onlyBreaks = (machineChartEvents||[]).filter((ev:any)=> (ev.eventType ?? ev.EventType) != null && (ev.endTime ?? ev.EndTime) != null);
                      if (onlyBreaks.length === 0) return null;
                      return (
                        <div style={{ width:'100%', maxWidth: 720 }}>
                          <div style={{ fontWeight:600, marginTop: 8 }}>Duruş Detayları</div>
                          <ul style={{ margin: 0, paddingLeft: '18px' }}>
                            {onlyBreaks.map((ev:any, i:number)=> (
                              <li key={i} style={{ fontSize: '13px' }}>
                                {fmtHMm(ev.startTime ?? ev.StartTime)}–{fmtHMm(ev.endTime ?? ev.EndTime)} {reasonOf(ev)} ({durMin(ev)} dk)
                              </li>
                            ))}
                          </ul>
                        </div>
                      );
                    })()}
                  </div>
                );
              })()}
            </div>
          ) : (
            <div style={{ marginTop: '16px', padding: '20px', textAlign: 'center', color: '#6c757d' }}>
              Grafik verileri yok. Lütfen tarih seçip "Grafikleri Güncelle" butonuna basın.
            </div>
          )}
        </div>
      );
    } else if (activeReportChartSubTab === 'tailoring-charts') {
      return (
        <div className="admin-content-section">
          <h2>✂️ Terzilik İstasyonları - Planlanan vs Gerçekleşen</h2>
          <div className="report-filters" style={{ marginTop: '8px', display: 'flex', gap: '8px', alignItems: 'center' }}>
            <input type="date" className="form-input" value={reportStart} onChange={(e)=>setReportStart(e.target.value)} style={{ width: '140px', padding: '6px 8px', fontSize: '13px' }} />
            <input type="date" className="form-input" value={reportEnd} onChange={(e)=>setReportEnd(e.target.value)} style={{ width: '140px', padding: '6px 8px', fontSize: '13px' }} />
            <button className="btn btn-primary" onClick={fetchReports} style={{ padding: '6px 12px', fontSize: '13px' }}>Grafikleri Güncelle</button>
          </div>
          <div style={{ marginTop: '8px', fontSize: '13px', color: '#6b7280' }}>
            Terzilik istasyonları için planlanan ve gerçekleşen üretim miktarları...
          </div>
          {tailoringStations && tailoringStations.length > 0 ? (
            <div style={{ 
              display: 'grid',
              gridTemplateColumns: 'repeat(auto-fit, minmax(280px, 1fr))',
              gap: '20px', 
              padding: '20px',
              background: '#f8f9fa',
              borderRadius: '8px',
              marginTop: '16px'
            }}>
              {tailoringStations.map((station: any) => {
                // Tüm istasyonlar arasından maksimumu bul
                const allPlanned = tailoringStations.map((s: any) => s.plannedQuantity || 0);
                const allActual = tailoringStations.map((s: any) => s.currentQuantity || 0);
                const maxValue = Math.max(...allPlanned, ...allActual, 1);
                
                const plannedHeight = ((station.plannedQuantity || 0) / maxValue) * 100;
                const actualHeight = ((station.currentQuantity || 0) / maxValue) * 100;
                const progressPercent = station.plannedQuantity > 0 ? (station.currentQuantity / station.plannedQuantity) * 100 : 0;
                
                return (
                  <div key={station.id} style={{ 
                    padding: '20px',
                    background: 'white',
                    borderRadius: '12px',
                    boxShadow: '0 2px 8px rgba(0,0,0,0.1)',
                    display: 'flex',
                    flexDirection: 'column',
                    gap: '15px'
                  }}>
                    {/* Başlık */}
                    <div style={{ textAlign: 'center' }}>
                      <div style={{ fontWeight: '700', fontSize: '16px', color: '#1f2937', marginBottom: '4px' }}>
                        {station.name}
                      </div>
                      <div style={{ fontSize: '13px', color: '#6b7280' }}>
                        {station.productName}
                      </div>
                      <div style={{ 
                        fontSize: '20px', 
                        color: progressPercent >= 100 ? '#059669' : progressPercent >= 80 ? '#d97706' : '#dc2626',
                        fontWeight: '700',
                        marginTop: '8px'
                      }}>
                        %{progressPercent.toFixed(0)}
                      </div>
                    </div>
                    
                    {/* Column Chart - YENİ YAKLAŞIM */}
                    <div style={{ 
                      display: 'flex', 
                      justifyContent: 'center',
                      gap: '50px',
                      padding: '20px'
                    }}>
                      {/* Planlanan Çubuk */}
                      <div style={{ textAlign: 'center', width: '80px' }}>
                        <div style={{ fontSize: '16px', fontWeight: '700', color: '#3b82f6', marginBottom: '8px' }}>
                          {station.plannedQuantity}
                        </div>
                        <div style={{ height: '200px', display: 'flex', alignItems: 'flex-end', justifyContent: 'center' }}>
                          <div style={{
                            width: '60px',
                            height: `${plannedHeight}%`,
                            background: 'linear-gradient(180deg, #60a5fa 0%, #3b82f6 100%)',
                            borderRadius: '6px 6px 0 0',
                            boxShadow: '0 4px 10px rgba(59, 130, 246, 0.4)',
                            border: '2px solid #3b82f6',
                            minHeight: '5px'
                          }}></div>
                        </div>
                        <div style={{ fontSize: '13px', fontWeight: '600', color: '#374151', marginTop: '8px' }}>
                          Planlanan
                        </div>
                      </div>
                      
                      {/* Gerçekleşen Çubuk */}
                      <div style={{ textAlign: 'center', width: '80px' }}>
                        <div style={{ 
                          fontSize: '16px', 
                          fontWeight: '700', 
                          color: progressPercent >= 100 ? '#10b981' : progressPercent >= 80 ? '#f59e0b' : '#ef4444',
                          marginBottom: '8px'
                        }}>
                          {station.currentQuantity || 0}
                        </div>
                        <div style={{ height: '200px', display: 'flex', alignItems: 'flex-end', justifyContent: 'center' }}>
                          <div style={{
                            width: '60px',
                            height: `${actualHeight}%`,
                            background: progressPercent >= 100 
                              ? 'linear-gradient(180deg, #34d399 0%, #10b981 100%)'
                              : progressPercent >= 80 
                              ? 'linear-gradient(180deg, #fbbf24 0%, #f59e0b 100%)'
                              : 'linear-gradient(180deg, #f87171 0%, #ef4444 100%)',
                            borderRadius: '6px 6px 0 0',
                            boxShadow: progressPercent >= 100 
                              ? '0 4px 10px rgba(16, 185, 129, 0.4)'
                              : progressPercent >= 80 
                              ? '0 4px 10px rgba(245, 158, 11, 0.4)'
                              : '0 4px 10px rgba(239, 68, 68, 0.4)',
                            border: `2px solid ${progressPercent >= 100 ? '#10b981' : progressPercent >= 80 ? '#f59e0b' : '#ef4444'}`,
                            minHeight: '5px'
                          }}></div>
                        </div>
                        <div style={{ fontSize: '13px', fontWeight: '600', color: '#374151', marginTop: '8px' }}>
                          Gerçekleşen
                        </div>
                      </div>
                    </div>
                    
                    {/* Durum Badge */}
                    <div style={{ textAlign: 'center', paddingTop: '12px', borderTop: '2px solid #e5e7eb' }}>
                      <span style={{
                        padding: '6px 14px',
                        borderRadius: '20px',
                        fontSize: '12px',
                        fontWeight: '600',
                        background: station.status === 'Completed' ? '#dcfce7' : 
                                   station.status === 'InProgress' ? '#fef3c7' : '#e0e7ff',
                        color: station.status === 'Completed' ? '#166534' : 
                               station.status === 'InProgress' ? '#92400e' : '#3730a3',
                        boxShadow: '0 2px 4px rgba(0,0,0,0.1)'
                      }}>
                        {station.status === 'Planned' && '📅 Planlanan'}
                        {station.status === 'InProgress' && '⚙️ Devam Eden'}
                        {station.status === 'Completed' && '✅ Tamamlandı'}
                      </span>
                    </div>
                  </div>
                );
              })}
            </div>
          ) : (
            <div style={{ marginTop: '20px', textAlign: 'center', color: '#6b7280' }}>
              Terzilik istasyonu bulunamadı.
            </div>
          )}
        </div>
      );
    } else if (activeReportChartSubTab === 'packaging-charts') {
      return (
        <div className="admin-content-section">
          <h2>📦 Paketleme İstasyonları - Planlanan vs Gerçekleşen</h2>
          <div className="report-filters" style={{ marginTop: '8px', display: 'flex', gap: '8px', alignItems: 'center' }}>
            <input type="date" className="form-input" value={reportStart} onChange={(e)=>setReportStart(e.target.value)} style={{ width: '140px', padding: '6px 8px', fontSize: '13px' }} />
            <input type="date" className="form-input" value={reportEnd} onChange={(e)=>setReportEnd(e.target.value)} style={{ width: '140px', padding: '6px 8px', fontSize: '13px' }} />
            <button className="btn btn-primary" onClick={fetchReports} style={{ padding: '6px 12px', fontSize: '13px' }}>Grafikleri Güncelle</button>
          </div>
          <div style={{ marginTop: '8px', fontSize: '13px', color: '#6b7280' }}>
            Paketleme istasyonları için planlanan ve gerçekleşen üretim miktarları...
          </div>
          {packagingStations && packagingStations.length > 0 ? (
            <div style={{ 
              display: 'grid',
              gridTemplateColumns: 'repeat(auto-fit, minmax(280px, 1fr))',
              gap: '20px', 
              padding: '20px',
              background: '#f8f9fa',
              borderRadius: '8px',
              marginTop: '16px'
            }}>
              {packagingStations.map((station: any) => {
                // currentQuantity veya packagedQuantity kullan (backend'den gelebilir)
                const actualQty = station.currentQuantity ?? station.packagedQuantity ?? station.actualQuantity ?? 0;
                const plannedQty = station.plannedQuantity || 0;
                
                // Tüm istasyonlar arasından maksimumu bul
                const allPlanned = packagingStations.map((s: any) => s.plannedQuantity || 0);
                const allActual = packagingStations.map((s: any) => s.currentQuantity ?? s.packagedQuantity ?? s.actualQuantity ?? 0);
                const maxValue = Math.max(...allPlanned, ...allActual, 1);
                
                const plannedHeight = (plannedQty / maxValue) * 100;
                const actualHeight = (actualQty / maxValue) * 100;
                const progressPercent = plannedQty > 0 ? (actualQty / plannedQty) * 100 : 0;
                
                return (
                  <div key={station.id} style={{ 
                    padding: '20px',
                    background: 'white',
                    borderRadius: '12px',
                    boxShadow: '0 2px 8px rgba(0,0,0,0.1)',
                    display: 'flex',
                    flexDirection: 'column',
                    gap: '15px'
                  }}>
                    {/* Başlık */}
                    <div style={{ textAlign: 'center' }}>
                      <div style={{ fontWeight: '700', fontSize: '16px', color: '#1f2937', marginBottom: '4px' }}>
                        {station.name}
                      </div>
                      <div style={{ fontSize: '13px', color: '#6b7280' }}>
                        {station.productName} • {station.availablePackagingTypes}
                      </div>
                      <div style={{ 
                        fontSize: '20px', 
                        color: progressPercent >= 100 ? '#059669' : progressPercent >= 80 ? '#d97706' : '#dc2626',
                        fontWeight: '700',
                        marginTop: '8px'
                      }}>
                        %{progressPercent.toFixed(0)}
                      </div>
                    </div>
                    
                    {/* Column Chart - YENİ YAKLAŞIM */}
                    <div style={{ 
                      display: 'flex', 
                      justifyContent: 'center',
                      gap: '50px',
                      padding: '20px'
                    }}>
                      {/* Planlanan Çubuk */}
                      <div style={{ textAlign: 'center', width: '80px' }}>
                        <div style={{ fontSize: '16px', fontWeight: '700', color: '#3b82f6', marginBottom: '8px' }}>
                          {plannedQty}
                        </div>
                        <div style={{ height: '200px', display: 'flex', alignItems: 'flex-end', justifyContent: 'center' }}>
                          <div style={{
                            width: '60px',
                            height: `${plannedHeight}%`,
                            background: 'linear-gradient(180deg, #60a5fa 0%, #3b82f6 100%)',
                            borderRadius: '6px 6px 0 0',
                            boxShadow: '0 4px 10px rgba(59, 130, 246, 0.4)',
                            border: '2px solid #3b82f6',
                            minHeight: '5px'
                          }}></div>
                        </div>
                        <div style={{ fontSize: '13px', fontWeight: '600', color: '#374151', marginTop: '8px' }}>
                          Planlanan
                        </div>
                      </div>
                      
                      {/* Gerçekleşen Çubuk */}
                      <div style={{ textAlign: 'center', width: '80px' }}>
                        <div style={{ 
                          fontSize: '16px', 
                          fontWeight: '700', 
                          color: progressPercent >= 100 ? '#10b981' : progressPercent >= 80 ? '#f59e0b' : '#ef4444',
                          marginBottom: '8px'
                        }}>
                          {actualQty}
                        </div>
                        <div style={{ height: '200px', display: 'flex', alignItems: 'flex-end', justifyContent: 'center' }}>
                          <div style={{
                            width: '60px',
                            height: `${actualHeight}%`,
                            background: progressPercent >= 100 
                              ? 'linear-gradient(180deg, #34d399 0%, #10b981 100%)'
                              : progressPercent >= 80 
                              ? 'linear-gradient(180deg, #fbbf24 0%, #f59e0b 100%)'
                              : 'linear-gradient(180deg, #f87171 0%, #ef4444 100%)',
                            borderRadius: '6px 6px 0 0',
                            boxShadow: progressPercent >= 100 
                              ? '0 4px 10px rgba(16, 185, 129, 0.4)'
                              : progressPercent >= 80 
                              ? '0 4px 10px rgba(245, 158, 11, 0.4)'
                              : '0 4px 10px rgba(239, 68, 68, 0.4)',
                            border: `2px solid ${progressPercent >= 100 ? '#10b981' : progressPercent >= 80 ? '#f59e0b' : '#ef4444'}`,
                            minHeight: '5px'
                          }}></div>
                        </div>
                        <div style={{ fontSize: '13px', fontWeight: '600', color: '#374151', marginTop: '8px' }}>
                          Gerçekleşen
                        </div>
                      </div>
                    </div>
                    
                    {/* Durum Badge */}
                    <div style={{ textAlign: 'center', paddingTop: '12px', borderTop: '2px solid #e5e7eb' }}>
                      <span style={{
                        padding: '6px 14px',
                        borderRadius: '20px',
                        fontSize: '12px',
                        fontWeight: '600',
                        background: station.status === 'Completed' ? '#dcfce7' : 
                                   station.status === 'InProgress' ? '#fef3c7' : '#e0e7ff',
                        color: station.status === 'Completed' ? '#166534' : 
                               station.status === 'InProgress' ? '#92400e' : '#3730a3',
                        boxShadow: '0 2px 4px rgba(0,0,0,0.1)'
                      }}>
                        {station.status === 'Planned' && '📅 Planlanan'}
                        {station.status === 'InProgress' && '⚙️ Devam Eden'}
                        {station.status === 'Completed' && '✅ Tamamlandı'}
                      </span>
                    </div>
                  </div>
                );
              })}
            </div>
          ) : (
            <div style={{ marginTop: '20px', textAlign: 'center', color: '#6b7280' }}>
              Paketleme istasyonu bulunamadı.
            </div>
          )}
        </div>
      );
    } else {
      // employee-charts
      return (
        <div className="admin-content-section">
          <h2>👥 Çalışan Grafikler</h2>
          {/* Legend Açıklama Kutusu */}
          <div style={{ background: '#f1f5f9', border: '1px solid #cbd5e1', borderRadius: 8, padding: '12px 16px', margin: '12px 0', fontSize: 13, color: '#334155', maxWidth: 600 }}>
            <ul style={{ margin: '8px 0 0 0', padding: '0 0 0 18px' }}>
              <li><span style={{ display: 'inline-block', width: 14, height: 14, background: '#6366f1', borderRadius: 3, marginRight: 6, verticalAlign: 'middle' }}></span> <b>Vardiya Süresi:</b> Vardiya başlangıcı ile bitişi arasındaki toplam süredir. Makinenin/çalışanın ölçüm yaptığı zaman bloğunu gösterir.</li>
              <li><span style={{ display: 'inline-block', width: 14, height: 14, background: '#16a34a', borderRadius: 3, marginRight: 6, verticalAlign: 'middle' }}></span> <b>Etkin Süre:</b> Çalışanın makine başında aktif olarak çalıştığı süre.</li>
              <li><span style={{ display: 'inline-block', width: 14, height: 14, background: '#f59e0b', borderRadius: 3, marginRight: 6, verticalAlign: 'middle' }}></span> <b>Kişisel Mola:</b> Çalışanın kişisel nedenlerle (yemek, tuvalet, dinlenme vb.) verdiği molalar.</li>
              <li><span style={{ display: 'inline-block', width: 14, height: 14, background: '#ef4444', borderRadius: 3, marginRight: 6, verticalAlign: 'middle' }}></span> <b>Makine Duruşu:</b> Çalışanın çalıştığı makinenin arıza veya başka bir nedenle durduğu süre.</li>
              <li><span style={{ display: 'inline-block', width: 14, height: 14, background: '#5e094b', borderRadius: 3, marginRight: 6, verticalAlign: 'middle' }}></span> <b>Makine Başlatılmadı:</b> Çalışanın vardiya başında makineyi başlatmadığı süre.</li>
              <li><span style={{ display: 'inline-block', width: 14, height: 14, background: '#94a3b8', borderRadius: 3, marginRight: 6, verticalAlign: 'middle' }}></span> <b>Kalan Süre (Vardiya):</b> Çalışanın vardiya süresinde herhangi bir makinede çalışmadığı süre.</li>
            </ul>
          </div>
          <div className="report-filters" style={{ marginTop: '8px', display: 'flex', gap: '8px', alignItems: 'center' }}>
            <input type="date" className="form-input" value={reportStart} onChange={(e)=>setReportStart(e.target.value)} style={{ width: '140px', padding: '6px 8px', fontSize: '13px' }} />
            <input type="date" className="form-input" value={reportEnd} onChange={(e)=>setReportEnd(e.target.value)} style={{ width: '140px', padding: '6px 8px', fontSize: '13px' }} />
            <button className="btn btn-primary" onClick={fetchReports} style={{ padding: '6px 12px', fontSize: '13px' }}>Grafikleri Güncelle</button>
          </div>

          {employeeReport && employeeReport.length > 0 ? (
            <div style={{ marginTop: '16px' }}>
              <div style={{ display: 'flex', gap: '8px', alignItems: 'center', marginBottom: '8px' }}>
                <div style={{ fontWeight: 600 }}>👥 Çalışan Verimliliği</div>
                <select className="form-select" style={{ maxWidth: 220 }} value={employeeChartEmployeeId} onChange={(e)=>setEmployeeChartEmployeeId(e.target.value)}>
                  <option value="all">Tümü (ortalama)</option>
                  {employeeReport.map((e:any, idx:number)=> (
                    <option key={idx} value={String(e.employeeId || idx)}>{e.employeeName}</option>
                  ))}
                </select>
              </div>
              {(() => {
                const pick = employeeChartEmployeeId === 'all' ? null : employeeReport.find((x:any, idx:number)=> String(x.employeeId || idx) === employeeChartEmployeeId);
                const list = pick ? [pick] : employeeReport;
                const avg = (arr:number[]) => (arr.length ? arr.reduce((a,c)=> a+Number(c||0),0)/arr.length : 0);
                const totalAvg = avg(list.map((r:any)=> Number(r.totalWorkHours || 0)));
                // Tablo ile tutarlı olması için totalBreakHoursForDisplay kullan
                const breakAvg = avg(list.map((r:any)=> Number(r.totalBreakHoursForDisplay ?? r.personalBreakHours ?? 0)));
                const machineDownAvg = avg(list.map((r:any)=> Number(r.machineDowntimeHours || 0))); // YENİ
                // Makine başlatılmadı süresi (backend'den geliyor olabilir)
                const makineBaslatilmadiHours = avg(list.map((r:any)=> Number(r.makineBaslatilmadiHours || 0)));
                const makineBaslatilmadiMin = Math.round((makineBaslatilmadiHours || 0) * 60);
                // Backend'den gelen effectiveHours kullan, yoksa hesapla
                const effective = avg(list.map((r:any)=> Number(r.effectiveHours || 0)));
                const effectiveMin = Math.round((effective || 0) * 60);
                // Boş Süre (Vardiya) artık backend'den geliyor
                const idle = avg(list.map((r:any)=> Number(r.idleHours || 0)));
                const shiftFromBackend = avg(list.map((r:any)=> Number(r.totalShiftHours || 0)));
                const shift = shiftFromBackend > 0 ? shiftFromBackend : Number(activeShiftHours || 0);

                // Pie chart için tüm değerleri dakika cinsine çevir
                const breakMin = Math.round(breakAvg * 60);
                const machineDownMin = Math.round(machineDownAvg * 60);
                const idleMin = Math.round(idle * 60);
                const totalAvgMin = Math.round(totalAvg * 60);
                // Pie chart toplamı için vardiya varsa shift'i dakika cinsine çevir
                let sumMin = 0;
                if (shift > 0) {
                  sumMin = Math.round(shift * 60);
                } else {
                  sumMin = Math.max(totalAvgMin, effectiveMin + breakMin + machineDownMin + makineBaslatilmadiMin);
                }
                if (sumMin < 1 && (totalAvgMin > 0 || breakMin > 0 || machineDownMin > 0 || effectiveMin > 0 || makineBaslatilmadiMin > 0)) {
                  sumMin = Math.max(totalAvgMin, effectiveMin) + breakMin + machineDownMin + makineBaslatilmadiMin;
                }
                const size = 240; const stroke = 22; const radius = (size - stroke) / 2; const circ = 2 * Math.PI * radius;

                const fmtHM = (h:number) => { const hrs = Math.floor(h); const mins = Math.round((h - hrs) * 60); return hrs > 0 ? `${hrs} s ${mins} dk` : `${mins} dk`; };
                const avgEffPercent = list.length ? (list.reduce((a:number,c:any)=> a + Number(c.efficiencyPercent||0), 0) / list.length) : 0;

                return (
                  <div style={{ display:'flex', alignItems:'center', gap:'24px', flexWrap:'wrap', justifyContent: 'center', padding: '20px' }}>
                    <div style={{ display: 'flex', justifyContent: 'center', alignItems: 'center' }}>
                      <svg width={size} height={size} viewBox={`0 0 ${size} ${size}`}>
                        {/* Arka plan çemberi */}
                        <circle cx={size/2} cy={size/2} r={radius} stroke="#e5e7eb" strokeWidth={stroke} fill="none" />
                        {(() => {
                          // Her dilim için path oluştur
                          const createArc = (startAngle: number, endAngle: number, color: string) => {
                            if (endAngle <= startAngle) return null;
                            // Tam daire için (360 derece) özel durum - circle kullan
                            if (endAngle - startAngle >= 359.9) {
                              return <circle key={color} cx={size/2} cy={size/2} r={radius} stroke={color} strokeWidth={stroke} fill="none" />;
                            }
                            const start = polarToCartesian(size/2, size/2, radius, endAngle);
                            const end = polarToCartesian(size/2, size/2, radius, startAngle);
                            const largeArcFlag = endAngle - startAngle <= 180 ? "0" : "1";
                            const d = [
                              "M", start.x, start.y,
                              "A", radius, radius, 0, largeArcFlag, 0, end.x, end.y
                            ].join(" ");
                            return <path key={color} d={d} stroke={color} strokeWidth={stroke} fill="none" />;
                          };
                          
                          const polarToCartesian = (cx: number, cy: number, r: number, angle: number) => {
                            const rad = (angle - 90) * Math.PI / 180.0;
                            return { x: cx + (r * Math.cos(rad)), y: cy + (r * Math.sin(rad)) };
                          };
                          
                          // Açıları hesapla (0-360 derece) - sum=0 kontrolü
                          if (sumMin <= 0) {
                            // Veri yoksa boş grafik göster
                            return <circle cx={size/2} cy={size/2} r={radius} stroke="#e5e7eb" strokeWidth={stroke} fill="none" />;
                          }
                          
                          // Açıları hesapla (0-360 derece arasında)
                          const effAngle = (effectiveMin / sumMin) * 360;
                          const brkAngle = (breakAvg / sumMin) * 360;
                          const machineDownAngle = (machineDownAvg / sumMin) * 360;
                          const makineBaslatilmadiAngle = (makineBaslatilmadiMin / sumMin) * 360;
                          // Açıları sırayla biriktirerek hesapla
                          const angles = [
                            { start: 0, end: effAngle, color: "#16a34a" },
                            { start: effAngle, end: effAngle + brkAngle, color: "#f59e0b" },
                            { start: effAngle + brkAngle, end: effAngle + brkAngle + machineDownAngle, color: "#ef4444" },
                            { start: effAngle + brkAngle + machineDownAngle, end: effAngle + brkAngle + machineDownAngle + makineBaslatilmadiAngle, color: "#d32f2f" }
                          ];
                          
                          return (
                            <>
                              {angles.map((angle, idx) => {
                                if (angle.end - angle.start > 0.1) {
                                  return createArc(angle.start, angle.end, angle.color);
                                }
                                return null;
                              })}
                            </>
                          );
                        })()}
                        <text x="50%" y="50%" dominantBaseline="middle" textAnchor="middle" fontSize="20" fontWeight="700">%{avgEffPercent.toFixed(1)}</text>
                      </svg>
                    </div>
                    <div style={{ display:'grid', gap:'8px', minWidth: 280 }}>
                      {shift > 0 && (
                        <div style={{ display:'flex', alignItems:'center', gap:'8px', paddingBottom: '8px', borderBottom: '1px solid #e5e7eb' }}>
                          <span style={{ width:16, height:16, background:'#6366f1', display:'inline-block', borderRadius:3 }}></span>
                          <span style={{ fontSize: '18px', color:'#6366f1' }}>&rarr;</span>
                          <span style={{ fontSize: '14px', fontWeight: '600' }}>Vardiya Süresi: <strong>{fmtHM(shift)}</strong></span>
                        </div>
                      )}
                      <div style={{ display:'flex', alignItems:'center', gap:'8px' }}>
                        <span style={{ width:16, height:16, background:'#16a34a', display:'inline-block', borderRadius:3 }}></span>
                        <span style={{ fontSize: '18px', color:'#16a34a' }}>&rarr;</span>
                        <span style={{ fontSize: '14px' }}>Etkin Süre: <strong>{fmtHM(effective)}</strong></span>
                      </div>
                      <div style={{ display:'flex', alignItems:'center', gap:'8px' }}>
                        <span style={{ width:16, height:16, background:'#f59e0b', display:'inline-block', borderRadius:3 }}></span>
                        <span style={{ fontSize: '18px', color:'#f59e0b' }}>&rarr;</span>
                        <span style={{ fontSize: '14px' }}>Mola Süresi: <strong>{fmtHM(breakAvg)}</strong></span>
                      </div>
                      <div style={{ display:'flex', alignItems:'center', gap:'8px' }}>
                        <span style={{ width:16, height:16, background:'#c448bd', display:'inline-block', borderRadius:3 }}></span>
                        <span style={{ fontSize: '18px', color:'#c448bd' }}>&rarr;</span>
                        <span style={{ fontSize: '14px' }}>Makine Duruşu: <strong>{fmtHM(machineDownAvg)}</strong></span>
                      </div>
                      <div style={{ display:'flex', alignItems:'center', gap:'8px' }}>
                        <span style={{ width:16, height:16, background:'#d32f2f', display:'inline-block', borderRadius:3 }}></span>
                        <span style={{ fontSize: '18px', color:'#d32f2f' }}>&rarr;</span>
                        <span style={{ fontSize: '14px' }}>Makine Başlatılmadı: <strong>{fmtHM(makineBaslatilmadiHours)}</strong></span>
                      </div>
                      <div style={{ display:'flex', alignItems:'center', gap:'8px' }}>
                        <span style={{ width:16, height:16, background:'#2563eb', display:'inline-block', borderRadius:3 }}></span>
                        <span style={{ fontSize: '18px', color:'#2563eb' }}>&rarr;</span>
                        <span style={{ fontSize: '14px' }}>Toplam Çalışma: <strong>{fmtHM(totalAvg)}</strong></span>
                      </div>
                    </div>
                  </div>
                );
              })()}
            </div>
          ) : (
            <div style={{ marginTop: '16px', padding: '20px', textAlign: 'center', color: '#6c757d' }}>
              Grafik verileri yok. Lütfen tarih seçip "Grafikleri Güncelle" butonuna basın.
            </div>
          )}
        </div>
      );
    }
  };

  const renderPlanningTab = () => {
    switch (planningSubTab) {
      case 'productionOrders': return renderProductionOrdersTab();
      case 'tailoringStations': return renderTailoringStationsTab();
      case 'packagingStations': return renderPackagingStationsTab();
      default: return renderProductionOrdersTab();
    }
  };

  const renderActiveTab = () => {
    switch (activeTab) {
      case 'employees': return renderEmployeesTab();
      case 'machines': return renderMachinesTab();
      case 'management': return renderManagementTab();
      case 'reports': return renderReportsTab();
      case 'reportCharts': return renderReportChartsTab();
      case 'planning': return renderPlanningTab();
      default: return renderEmployeesTab();
    }
  };

  if (!isAuthenticated) {
    return <AdminLogin onLogin={setIsAuthenticated} />;
  }

  if (loading) {
    return (
      <div style={{ textAlign: 'center', marginTop: '20%' }}>
        <h2>Veriler yükleniyor...</h2>
        <div className="spinner"></div>
      </div>
    );
  }

  return (
    <div className="admin-panel">
      <button onClick={() => setShowMachineAssignModal(true)} style={{position:'absolute',top:16,right:16,zIndex:1000}}>Makine Ayarları</button>
      {showMachineAssignModal && (
        <div style={{position:'fixed',top:0,left:0,width:'100vw',height:'100vh',background:'#0008',display:'flex',alignItems:'center',justifyContent:'center',zIndex:1001}}>
          <MachineSelectSettings
            machines={machines.map(m => ({ id: m.id, name: m.name }))}
            selectedMachineId={localAssignedMachineId}
            onSelect={id => { handleAssignMachine(id); setShowMachineAssignModal(false); }}
          />
          <button onClick={() => setShowMachineAssignModal(false)} style={{position:'absolute',top:24,right:24,fontSize:24}}>✕</button>
        </div>
      )}
      <MachineStartWarnings showCloseButton />
      {selectedMachineId && (
        <div
          className="modal-overlay"
          onClick={() => {
            setSelectedMachineId(null);
            setSelectedMachineName('');
            setMachineEmployees([]);
          }}
        >
          <div className="modal-content" style={{ maxWidth: '520px' }} onClick={(e) => e.stopPropagation()}>
            <div className="modal-header">
              <h3>🏭 {selectedMachineName} - Çalışanlar</h3>
              <button
                className="btn btn-secondary"
                onClick={() => {
                  setSelectedMachineId(null);
                  setSelectedMachineName('');
                  setMachineEmployees([]);
                }}
              >
                ✕ Kapat
              </button>
            </div>
            <div className="modal-body">
              <div className="table-container">
                <table className="data-table">
                  <thead>
                    <tr>
                      <th>Aktif Çalışan</th>
                    </tr>
                  </thead>
                  <tbody>
                    {machineEmployees.length === 0 && (
                      <tr><td style={{ color: '#6c757d' }}>Aktif çalışan bulunmuyor.</td></tr>
                    )}
                    {machineEmployees.map((row, index) => (
                      <tr key={row.id || index}>
                        <td><strong>{row.employeeName}</strong></td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </div>
          </div>
        </div>
      )}
      {showAdminUserModal && editingAdminUser && (
        <div className="modal-overlay" onClick={() => { setShowAdminUserModal(false); setEditingAdminUser(null); }}>
          <div className="modal-content" style={{ maxWidth: '460px' }} onClick={(e) => e.stopPropagation()}>
            <h3>{editingAdminUser.id ? 'Yönetici Düzenle' : 'Yeni Yönetici'}</h3>
            <div style={{ marginTop: '1rem', display: 'grid', gap: '0.85rem' }}>
              <div>
                <label style={{ display: 'block', marginBottom: '0.35rem', fontWeight: 600 }}>Kullanıcı Adı</label>
                <input
                  className="production-textbox"
                  value={editingAdminUser.username}
                  onChange={(e) => setEditingAdminUser({ ...editingAdminUser, username: e.target.value })}
                  style={{ width: '100%' }}
                />
              </div>
              <div>
                <label style={{ display: 'block', marginBottom: '0.35rem', fontWeight: 600 }}>
                  {editingAdminUser.id ? 'Yeni Şifre (boş bırakılırsa değişmez)' : 'Şifre'}
                </label>
                <input
                  type="password"
                  className="production-textbox"
                  value={editingAdminUser.password}
                  onChange={(e) => setEditingAdminUser({ ...editingAdminUser, password: e.target.value })}
                  style={{ width: '100%' }}
                />
              </div>
              <label style={{ display: 'flex', alignItems: 'center', gap: '0.5rem' }}>
                <input
                  type="checkbox"
                  checked={editingAdminUser.isActive}
                  onChange={(e) => setEditingAdminUser({ ...editingAdminUser, isActive: e.target.checked })}
                />
                Aktif
              </label>
            </div>
            <div style={{ display: 'flex', gap: '0.75rem', marginTop: '1.25rem' }}>
              <button className="btn btn-primary" style={{ flex: 1 }} onClick={saveAdminUser}>Kaydet</button>
              <button className="btn btn-secondary" style={{ flex: 1 }} onClick={() => { setShowAdminUserModal(false); setEditingAdminUser(null); }}>İptal</button>
            </div>
          </div>
        </div>
      )}
      {showEmployeeModal && editingEmployee && (
        <div className="modal-overlay" onClick={() => { setShowEmployeeModal(false); setEditingEmployee(null); }}>
          <div className="modal-content" style={{ maxWidth: '480px' }} onClick={(e) => e.stopPropagation()}>
            <h3>{editingEmployee.id ? 'Çalışan Düzenle' : 'Yeni Çalışan'}</h3>
            <form
              autoComplete="off"
              onSubmit={(e) => { e.preventDefault(); saveManagedEmployee(); }}
              style={{ marginTop: '1rem', display: 'grid', gap: '0.85rem' }}
            >
              <div>
                <label style={{ display: 'block', marginBottom: '0.35rem', fontWeight: 600 }}>Ad Soyad</label>
                <input
                  className="production-textbox"
                  name="employee-full-name"
                  autoComplete="off"
                  value={editingEmployee.name}
                  onChange={(e) => setEditingEmployee({ ...editingEmployee, name: e.target.value })}
                  style={{ width: '100%' }}
                />
              </div>
              <div>
                <label style={{ display: 'block', marginBottom: '0.35rem', fontWeight: 600 }}>Kart Numarası</label>
                <input
                  className="production-textbox"
                  name="employee-card-number"
                  autoComplete="off"
                  value={editingEmployee.cardNumber}
                  onChange={(e) => setEditingEmployee({ ...editingEmployee, cardNumber: e.target.value })}
                  style={{ width: '100%' }}
                />
              </div>
              <div>
                <label style={{ display: 'block', marginBottom: '0.35rem', fontWeight: 600 }}>Departman</label>
                <input
                  className="production-textbox"
                  name="employee-department"
                  autoComplete="off"
                  value={editingEmployee.department}
                  onChange={(e) => setEditingEmployee({ ...editingEmployee, department: e.target.value })}
                  style={{ width: '100%' }}
                />
              </div>
              <div>
                <label style={{ display: 'block', marginBottom: '0.35rem', fontWeight: 600 }}>Pozisyon</label>
                <input
                  className="production-textbox"
                  name="employee-job-title"
                  autoComplete="off"
                  value={editingEmployee.position}
                  onChange={(e) => setEditingEmployee({ ...editingEmployee, position: e.target.value })}
                  style={{ width: '100%' }}
                />
              </div>
              <div>
                <label style={{ display: 'block', marginBottom: '0.35rem', fontWeight: 600 }}>
                  {editingEmployee.id ? 'Yeni Şifre (boş bırakılırsa değişmez)' : 'Şifre'}
                </label>
                <input
                  type="password"
                  className="production-textbox"
                  name="employee-worker-pin"
                  autoComplete="new-password"
                  value={editingEmployee.password}
                  onChange={(e) => setEditingEmployee({ ...editingEmployee, password: e.target.value })}
                  style={{ width: '100%' }}
                />
              </div>
              <div style={{ display: 'flex', gap: '0.75rem', marginTop: '0.4rem' }}>
                <button type="submit" className="btn btn-primary" style={{ flex: 1 }}>Kaydet</button>
                <button type="button" className="btn btn-secondary" style={{ flex: 1 }} onClick={() => { setShowEmployeeModal(false); setEditingEmployee(null); }}>İptal</button>
              </div>
            </form>
          </div>
        </div>
      )}
      {/* Vardiya Ekle/Düzenle Modal */}
      {showShiftBreaksModal && (
        <div className="modal-overlay" onClick={() => { setShowShiftBreaksModal(false); setEditingShift(null); }}>
          <div className="modal-content" style={{ maxWidth: '600px' }} onClick={(e) => e.stopPropagation()}>
            <h3>{editingShift ? '✏️ Vardiya Düzenle' : '➕ Yeni Vardiya Ekle'}</h3>
            
            <div style={{ marginTop: '20px' }}>
              <div style={{ marginBottom: '15px' }}>
                <label style={{ display: 'block', marginBottom: '5px', fontWeight: 500 }}>Vardiya Adı</label>
                <input
                  type="text"
                  value={editingShift ? editingShift.name : newShift.name}
                  onChange={(e) => editingShift ? setEditingShift({...editingShift, name: e.target.value}) : setNewShift({...newShift, name: e.target.value})}
                  className="form-input"
                  placeholder="Sabah Vardiyası"
                  style={{ width: '100%' }}
                />
              </div>
              
              <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '15px', marginBottom: '15px' }}>
                <div>
                  <label style={{ display: 'block', marginBottom: '5px', fontWeight: 500 }}>Başlangıç Tarihi</label>
                  <input
                    type="date"
                    value={editingShift ? (editingShift.startDate || '') : (newShift.startDate || '')}
                    onChange={(e) => editingShift ? setEditingShift({...editingShift, startDate: e.target.value}) : setNewShift({...newShift, startDate: e.target.value})}
                    className="form-input"
                    style={{ width: '100%' }}
                  />
                </div>
                <div>
                  <label style={{ display: 'block', marginBottom: '5px', fontWeight: 500 }}>Bitiş Tarihi</label>
                  <input
                    type="date"
                    value={editingShift ? (editingShift.endDate || '') : (newShift.endDate || '')}
                    onChange={(e) => editingShift ? setEditingShift({...editingShift, endDate: e.target.value}) : setNewShift({...newShift, endDate: e.target.value})}
                    className="form-input"
                    style={{ width: '100%' }}
                  />
                </div>
                <div>
                  <label style={{ display: 'block', marginBottom: '5px', fontWeight: 500 }}>Başlangıç Saati</label>
                  <input
                    type="time"
                    value={editingShift ? fromApiTimeToHHMM(editingShift.startTime) : newShift.start}
                    onChange={(e) => editingShift ? setEditingShift({...editingShift, startTime: e.target.value + ':00'}) : setNewShift({...newShift, start: e.target.value})}
                    className="form-input"
                    style={{ width: '100%' }}
                  />
                </div>
                <div>
                  <label style={{ display: 'block', marginBottom: '5px', fontWeight: 500 }}>Bitiş Saati</label>
                  <input
                    type="time"
                    value={editingShift ? fromApiTimeToHHMM(editingShift.endTime) : newShift.end}
                    onChange={(e) => editingShift ? setEditingShift({...editingShift, endTime: e.target.value + ':00'}) : setNewShift({...newShift, end: e.target.value})}
                    className="form-input"
                    style={{ width: '100%' }}
                  />
                </div>
              </div>
              
              <div style={{ marginBottom: '20px' }}>
                <label style={{ display: 'block', marginBottom: '5px', fontWeight: 500 }}>Açıklama</label>
                <input
                  type="text"
                  value={editingShift ? (editingShift.description || '') : (newShift.description || '')}
                  onChange={(e) => editingShift ? setEditingShift({...editingShift, description: e.target.value}) : setNewShift({...newShift, description: e.target.value})}
                  className="form-input"
                  placeholder="Vardiya açıklaması"
                  style={{ width: '100%' }}
                />
              </div>

              <div style={{ marginBottom: '20px' }}>
                <label style={{ display: 'flex', alignItems: 'center', gap: '8px', fontWeight: 500, cursor: 'pointer' }}>
                  <input
                    type="checkbox"
                    checked={editingShift ? editingShift.isDefault : newShift.isDefault}
                    onChange={(e) => editingShift
                      ? setEditingShift({ ...editingShift, isDefault: e.target.checked })
                      : setNewShift({ ...newShift, isDefault: e.target.checked })}
                  />
                  Varsayılan vardiya (makineye atama yoksa sistem bunu kullanır)
                </label>
              </div>
              
              <div style={{ display: 'flex', gap: '10px' }}>
                <button 
                  className="btn btn-primary" 
                  onClick={async () => {
                    if (editingShift) {
                      // Düzenleme
                      const body = {
                        name: editingShift.name,
                        startTime: editingShift.startTime,
                        endTime: editingShift.endTime,
                        startDate: editingShift.startDate,
                        endDate: editingShift.endDate,
                        description: editingShift.description || '',
                        isActive: editingShift.isActive,
                        isDefault: editingShift.isDefault
                      };
                      const res = await fetch(apiUrl(`/shifts/${editingShift.id}`), {
                        method: 'PUT',
                        headers: { 'Content-Type': 'application/json' },
                        body: JSON.stringify(body)
                      });
                      if (res.ok) {
                        setSuccess('Vardiya güncellendi');
                        setShowShiftBreaksModal(false);
                        setEditingShift(null);
                        await loadShifts();
                      } else {
                        setError('Güncelleme başarısız');
                      }
                    } else {
                      // Yeni ekleme
                      await createShift();
                      setShowShiftBreaksModal(false);
                    }
                  }}
                  style={{ flex: 1 }}
                >
                  {editingShift ? 'Güncelle' : 'Kaydet'}
                </button>
                <button 
                  className="btn btn-secondary" 
                  onClick={() => { setShowShiftBreaksModal(false); setEditingShift(null); }}
                  style={{ flex: 1 }}
                >
                  İptal
                </button>
              </div>
            </div>
          </div>
        </div>
      )}
      
      <header className="admin-header">
        <div className="admin-header-content">
          <h1>⚙️ Admin Paneli</h1>
          <div className="admin-user-info">
            <span>👤 {localStorage.getItem('adminUser')}</span>
            <button className="btn btn-secondary" onClick={handleLogout}>
              🚪 Çıkış Yap
            </button>
          </div>
        </div>
      </header>

      <div className="admin-layout">
        <aside className="admin-sidebar">
          <nav className="admin-nav">
            <button 
              className={`nav-item ${activeTab === 'employees' ? 'active' : ''}`}
              onClick={() => handleTabClick('employees')}
            >
              👥 Çalışan Durumları
            </button>
            <button 
              className={`nav-item ${activeTab === 'machines' ? 'active' : ''}`}
              onClick={() => handleTabClick('machines')}
            >
              🏭 Makine Durumları
            </button>
            <button 
              className={`nav-item ${activeTab === 'management' ? 'active' : ''}`}
              onClick={() => {
                setActiveTab('management');
                setShowManagementSubMenu(prev => !prev);
                // Diğer menüleri kapat
                setShowReportSubMenu(false);
                setShowReportChartSubMenu(false);
              }}
            >
              🛠️ Yönetim {showManagementSubMenu ? '▼' : '▶'}
            </button>
            {showManagementSubMenu && (
              <div className="submenu-nav">
                <button 
                  className={`submenu-nav-item ${managementSubTab === 'machine' ? 'active' : ''}`}
                  onClick={() => { 
                    setActiveTab('management'); 
                    setManagementSubTab('machine');
                  }}
                >
                  🏭 Makine Yönetimi
                </button>
                <button 
                  className={`submenu-nav-item ${managementSubTab === 'group' ? 'active' : ''}`}
                  onClick={() => { 
                    setActiveTab('management'); 
                    setManagementSubTab('group');
                  }}
                >
                  🏷️ Makine Grup Yönetimi
                </button>
                <button 
                  className={`submenu-nav-item ${managementSubTab === 'employee' ? 'active' : ''}`}
                  onClick={() => { 
                    setActiveTab('management'); 
                    setManagementSubTab('employee');
                  }}
                >
                  👤 Çalışan Yönetimi
                </button>
                <button 
                  className={`submenu-nav-item ${managementSubTab === 'shift' ? 'active' : ''}`}
                  onClick={() => { 
                    setActiveTab('management'); 
                    setManagementSubTab('shift');
                  }}
                >
                  ⏰ Vardiya Yönetimi
                </button>
                <button
                  className={`submenu-nav-item ${managementSubTab === 'admin' ? 'active' : ''}`}
                  onClick={() => {
                    setActiveTab('management');
                    setManagementSubTab('admin');
                  }}
                >
                  🔐 Yönetici Hesapları
                </button>
              </div>
            )}
            <button 
              className={`nav-item ${activeTab === 'reports' ? 'active' : ''}`}
              onClick={() => { 
                setActiveTab('reports'); 
                setShowReportSubMenu(prev => !prev);
                // Diğer menüleri kapat
                setShowManagementSubMenu(false);
                setShowReportChartSubMenu(false);
              }}
            >
              📊 Raporlar {showReportSubMenu ? '▼' : '▶'}
            </button>
            {/* Rapor Alt Menüleri */}
            {showReportSubMenu && (
              <div className="submenu-nav">
                <button 
                  className={`submenu-nav-item ${activeReportSubTab === 'daily' ? 'active' : ''}`}
                  onClick={() => { 
                    setActiveTab('reports'); 
                    setActiveReportSubTab('daily');
                    fetchReports(); // Verileri yükle
                  }}
                >
                  🏭 Makine Verimliliği
                </button>
                <button 
                  className={`submenu-nav-item ${activeReportSubTab === 'performance' ? 'active' : ''}`}
                  onClick={() => { 
                    setActiveTab('reports'); 
                    setActiveReportSubTab('performance');
                    fetchReports(); // Verileri yükle
                  }}
                >
                  👥 Çalışan Verimliliği
                </button>
              </div>
            )}
            
            <button 
              className={`nav-item ${activeTab === 'reportCharts' ? 'active' : ''}`}
              onClick={() => { 
                setActiveTab('reportCharts'); 
                setShowReportChartSubMenu(prev => !prev);
                // Diğer menüleri kapat
                setShowReportSubMenu(false);
                setShowManagementSubMenu(false);
              }}
            >
              📈 Rapor Grafikler {showReportChartSubMenu ? '▼' : '▶'}
            </button>
            {showReportChartSubMenu && (
              <div className="submenu-nav">
                <button 
                  className={`submenu-nav-item ${activeReportChartSubTab === 'capacity-charts' ? 'active' : ''}`}
                  onClick={() => { 
                    setActiveTab('reportCharts'); 
                    setActiveReportChartSubTab('capacity-charts');
                    fetchReports(); // Verileri yükle
                  }}
                >
                  📊 Kapasite & KPI
                </button>
                <button 
                  className={`submenu-nav-item ${activeReportChartSubTab === 'machine-charts' ? 'active' : ''}`}
                  onClick={() => { 
                    setActiveTab('reportCharts'); 
                    setActiveReportChartSubTab('machine-charts');
                    fetchReports(); // Verileri yükle
                  }}
                >
                  🏭 Makine Grafikler
                </button>
                <button 
                  className={`submenu-nav-item ${activeReportChartSubTab === 'employee-charts' ? 'active' : ''}`}
                  onClick={() => { 
                    setActiveTab('reportCharts'); 
                    setActiveReportChartSubTab('employee-charts');
                    fetchReports(); // Verileri yükle
                  }}
                >
                  👥 Çalışan Grafikler
                </button>
                <button 
                  className={`submenu-nav-item ${activeReportChartSubTab === 'production-charts' ? 'active' : ''}`}
                  onClick={() => { 
                    setActiveTab('reportCharts'); 
                    setActiveReportChartSubTab('production-charts');
                    fetchReports(); // Verileri yükle
                  }}
                >
                  📋 Üretim Emirleri
                </button>
                <button 
                  className={`submenu-nav-item ${activeReportChartSubTab === 'tailoring-charts' ? 'active' : ''}`}
                  onClick={() => { 
                    setActiveTab('reportCharts'); 
                    setActiveReportChartSubTab('tailoring-charts');
                    fetchReports();
                  }}
                >
                  ✂️ Terzilik İstasyonları
                </button>
                <button 
                  className={`submenu-nav-item ${activeReportChartSubTab === 'packaging-charts' ? 'active' : ''}`}
                  onClick={() => { 
                    setActiveTab('reportCharts'); 
                    setActiveReportChartSubTab('packaging-charts');
                    fetchReports();
                  }}
                >
                  📦 Paketleme İstasyonları
                </button>
              </div>
            )}
            
            <button 
              className={`nav-item ${activeTab === 'planning' ? 'active' : ''}`}
              onClick={() => { 
                setActiveTab('planning'); 
                setShowPlanningSubMenu(prev => !prev);
                // Diğer menüleri kapat
                setShowReportSubMenu(false);
                setShowReportChartSubMenu(false);
                setShowManagementSubMenu(false);
              }}
            >
              📋 Planlama {showPlanningSubMenu ? '▼' : '▶'}
            </button>
            {showPlanningSubMenu && (
              <div className="submenu-nav">
                <button 
                  className={`submenu-nav-item ${planningSubTab === 'productionOrders' ? 'active' : ''}`}
                  onClick={() => { 
                    setActiveTab('planning'); 
                    setPlanningSubTab('productionOrders');
                    loadProductionOrders();
                  }}
                >
                  📋 Üretim Emirleri
                </button>
                <button 
                  className={`submenu-nav-item ${planningSubTab === 'tailoringStations' ? 'active' : ''}`}
                  onClick={() => { 
                    setActiveTab('planning'); 
                    setPlanningSubTab('tailoringStations');
                    loadTailoringStations();
                  }}
                >
                  ✂️ Terzilik İstasyonları
                </button>
                <button 
                  className={`submenu-nav-item ${planningSubTab === 'packagingStations' ? 'active' : ''}`}
                  onClick={() => { 
                    setActiveTab('planning'); 
                    setPlanningSubTab('packagingStations');
                    loadPackagingStations();
                  }}
                >
                  📦 Paketleme İstasyonları
                </button>
              </div>
            )}
            
          </nav>
        </aside>

        <main className="admin-main">
          {error && <div className="alert alert-error">{error}</div>}
          {success && <div className="alert alert-success">{success}</div>}
          {renderActiveTab()}
        </main>
      </div>

      {/* Terzilik İstasyonu Detay Modal */}
      {tailoringDetail && (
        <div className="modal-overlay" onClick={() => setTailoringDetail(null)}>
          <div className="modal-content order-detail-modal" onClick={(e) => e.stopPropagation()}>
            <div className="modal-header">
              <h2>🧵 {tailoringDetail.name} - Detay</h2>
              <button className="close-btn" onClick={() => setTailoringDetail(null)}>×</button>
            </div>
            
            <div className="order-detail-body">
              <div className="detail-section">
                <h3>📦 Genel Bilgiler</h3>
                <div className="detail-grid">
                  <div className="detail-item">
                    <span className="detail-label">Ürün:</span>
                    <span className="detail-value">{tailoringDetail.productName || '-'}</span>
                  </div>
                  <div className="detail-item">
                    <span className="detail-label">Durum:</span>
                    <span className={`status-badge ${tailoringDetail.isActive ? 'status-inprogress' : 'status-completed'}`}>
                      {tailoringDetail.isActive ? '⚙️ Aktif' : '✅ Tamamlandı'}
                    </span>
                  </div>
                </div>
              </div>

              <div className="detail-section">
                <h3>🎯 Planlanan vs Gerçekleşen</h3>
                <div className="metrics-grid">
                  <div className="metric-card">
                    <div className="metric-label">Planlanan Miktar</div>
                    <div className="metric-value">{tailoringDetail.plannedQuantity || 0} adet</div>
                  </div>
                  <div className="metric-card">
                    <div className="metric-label">Gerçekleşen</div>
                    <div className="metric-value">{tailoringDetail.currentQuantity || 0} adet</div>
                  </div>
                  <div className="metric-card">
                    <div className="metric-label">İlerleme</div>
                    <div className="metric-value">
                      {tailoringDetail.plannedQuantity > 0 
                        ? ((tailoringDetail.currentQuantity || 0) / tailoringDetail.plannedQuantity * 100).toFixed(1) 
                        : 0}%
                    </div>
                  </div>
                </div>
              </div>

              <div className="detail-section">
                <h3>📅 Zaman Bilgileri</h3>
                <div className="metrics-grid" style={{ marginTop: '1rem' }}>
                  <div className="metric-card">
                    <div className="metric-label">İş Günü Sayısı</div>
                    <div className="metric-value">
                      {Math.ceil((new Date(tailoringDetail.endDate).getTime() - new Date(tailoringDetail.startDate).getTime()) / (1000 * 60 * 60 * 24)) + 1} gün
                    </div>
                  </div>
                  <div className="metric-card">
                    <div className="metric-label">Günlük Hedef</div>
                    <div className="metric-value">{tailoringDetail.dailyTargetQuantity} adet/gün</div>
                  </div>
                  <div className="metric-card">
                    <div className="metric-label">Personel Kullanımı</div>
                    <div className="metric-value">
                      {tailoringDetail.currentEmployees || 0} / {tailoringDetail.plannedEmployeeCount} kişi
                    </div>
                  </div>
                </div>
              </div>
            </div>
          </div>
        </div>
      )}

      {/* Paketleme İstasyonu Detay Modal */}
      {packagingDetail && (
        <div className="modal-overlay" onClick={() => setPackagingDetail(null)}>
          <div className="modal-content order-detail-modal" onClick={(e) => e.stopPropagation()}>
            <div className="modal-header">
              <h2>📦 {packagingDetail.name} - Detay</h2>
              <button className="close-btn" onClick={() => setPackagingDetail(null)}>×</button>
            </div>
            
            <div className="order-detail-body">
              <div className="detail-section">
                <h3>📦 Genel Bilgiler</h3>
                <div className="detail-grid">
                  <div className="detail-item">
                    <span className="detail-label">Ürün:</span>
                    <span className="detail-value">{packagingDetail.productName}</span>
                  </div>
                  <div className="detail-item">
                    <span className="detail-label">Paketleme Türü:</span>
                    <span className="detail-value">{packagingDetail.availablePackagingTypes || '-'}</span>
                  </div>
                  <div className="detail-item">
                    <span className="detail-label">Durum:</span>
                    <span className={`status-badge ${packagingDetail.isActive ? 'status-inprogress' : 'status-completed'}`}>
                      {packagingDetail.isActive ? '⚙️ Aktif' : '✅ Tamamlandı'}
                    </span>
                  </div>
                </div>
              </div>

              <div className="detail-section">
                <h3>🎯 Planlanan vs Gerçekleşen</h3>
                <div className="metrics-grid">
                  <div className="metric-card">
                    <div className="metric-label">Planlanan Miktar</div>
                    <div className="metric-value">{packagingDetail.plannedQuantity || 0} adet</div>
                  </div>
                  <div className="metric-card">
                    <div className="metric-label">Gerçekleşen</div>
                    <div className="metric-value">{packagingDetail.currentQuantity || 0} adet</div>
                  </div>
                  <div className="metric-card">
                    <div className="metric-label">İlerleme</div>
                    <div className="metric-value">
                      {packagingDetail.plannedQuantity > 0 
                        ? ((packagingDetail.currentQuantity || 0) / packagingDetail.plannedQuantity * 100).toFixed(1) 
                        : 0}%
                    </div>
                  </div>
                </div>
              </div>

              <div className="detail-section">
                <h3>📅 Zaman Bilgileri</h3>
                <div className="metrics-grid" style={{ marginTop: '1rem' }}>
                  <div className="metric-card">
                    <div className="metric-label">İş Günü Sayısı</div>
                    <div className="metric-value">
                      {Math.ceil((new Date(packagingDetail.endDate).getTime() - new Date(packagingDetail.startDate).getTime()) / (1000 * 60 * 60 * 24)) + 1} gün
                    </div>
                  </div>
                  <div className="metric-card">
                    <div className="metric-label">Günlük Hedef</div>
                    <div className="metric-value">{packagingDetail.dailyTargetQuantity || '-'} adet/gün</div>
                  </div>
                  <div className="metric-card">
                    <div className="metric-label">Personel Kullanımı</div>
                    <div className="metric-value">
                      {packagingDetail.currentEmployees || 0} / {packagingDetail.plannedEmployeeCount} kişi
                    </div>
                  </div>
                </div>
              </div>
            </div>
          </div>
        </div>
      )}

    </div>
  );
};

// Üretim Emri Form Komponenti
const ProductionOrderForm: React.FC<{
  order: ProductionOrder | null;
  machines: Machine[];
  onSave: (data: any) => void;
  onCancel: () => void;
}> = ({ order, machines, onSave, onCancel }) => {
  const [formData, setFormData] = useState({
    orderCode: order?.orderCode || '',
    productName: order?.productName || '',
    machineId: order?.machineId || (machines[0]?.id || 0),
    plannedQuantity: order?.plannedQuantity || 0,
    plannedEmployeeCount: order?.plannedEmployeeCount || 1,
    startDate: order?.startDate?.split('T')[0] || new Date().toISOString().split('T')[0],
    endDate: order?.endDate?.split('T')[0] || new Date().toISOString().split('T')[0],
    notes: order?.notes || '',
    createdBy: 'Admin'
  });

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    onSave(formData);
  };

  return (
    <div className="modal-overlay" onClick={onCancel}>
      <div className="modal-content" onClick={(e) => e.stopPropagation()}>
        <h3>{order ? 'Üretim Emrini Düzenle' : 'Yeni Üretim Emri'}</h3>
        <form onSubmit={handleSubmit}>
          <div className="form-group">
            <label>Emir Kodu *</label>
            <input
              type="text"
              className="form-input"
              value={formData.orderCode}
              onChange={(e) => setFormData({ ...formData, orderCode: e.target.value })}
              placeholder="ÜE-2025-001"
              required
            />
          </div>

          <div className="form-group">
            <label>Ürün/Müşteri Adı *</label>
            <input
              type="text"
              className="form-input"
              value={formData.productName}
              onChange={(e) => setFormData({ ...formData, productName: e.target.value })}
              placeholder="ABC Müşteri - Ürün A"
              required
            />
          </div>

          <div className="form-group">
            <label>Makine *</label>
            <select
              className="form-select"
              value={formData.machineId}
              onChange={(e) => setFormData({ ...formData, machineId: parseInt(e.target.value) })}
              required
            >
              {machines.map(m => (
                <option key={m.id} value={m.id}>{m.name}</option>
              ))}
            </select>
          </div>

          <div className="form-group">
            <label>Planlanan Miktar (adet) *</label>
            <input
              type="number"
              className="form-input"
              value={formData.plannedQuantity}
              onChange={(e) => setFormData({ ...formData, plannedQuantity: parseInt(e.target.value) })}
              onWheel={(e) => {
                e.preventDefault();
                e.currentTarget.blur();
              }}
              min="1"
              required
            />
          </div>

          <div className="form-group">
            <label>Planlanan Çalışan Sayısı *</label>
            <input
              type="number"
              className="form-input"
              value={formData.plannedEmployeeCount}
              onChange={(e) => setFormData({ ...formData, plannedEmployeeCount: parseInt(e.target.value) })}
              onWheel={(e) => {
                e.preventDefault();
                e.currentTarget.blur();
              }}
              min="1"
              required
            />
          </div>

          <div className="form-row">
            <div className="form-group">
              <label>Başlangıç Tarihi *</label>
              <input
                type="date"
                className="form-input"
                value={formData.startDate}
                onChange={(e) => setFormData({ ...formData, startDate: e.target.value })}
                required
              />
            </div>

            <div className="form-group">
              <label>Bitiş Tarihi *</label>
              <input
                type="date"
                className="form-input"
                value={formData.endDate}
                onChange={(e) => setFormData({ ...formData, endDate: e.target.value })}
                required
              />
            </div>
          </div>

          {/* Günlük hedef hesaplama */}
          {formData.startDate && formData.endDate && formData.plannedQuantity && (
            <div className="form-group" style={{ background: '#f8f9fa', padding: '10px', borderRadius: '5px', marginTop: '10px' }}>
              <label style={{ fontWeight: 'bold', color: '#495057' }}>📊 Hesaplanan Hedefler:</label>
              <div style={{ marginTop: '5px' }}>
                <div>📅 İş Günü: <strong>{Math.max(1, (new Date(formData.endDate).getTime() - new Date(formData.startDate).getTime()) / (1000 * 60 * 60 * 24) + 1)} gün</strong></div>
                <div>🎯 Günlük Hedef: <strong>{Math.round(formData.plannedQuantity / Math.max(1, Math.ceil((new Date(formData.endDate).getTime() - new Date(formData.startDate).getTime()) / (1000 * 60 * 60 * 24)) + 1))} adet/gün</strong></div>
                <div>👥 Planlanan Çalışan: <strong>{formData.plannedEmployeeCount} kişi</strong></div>
              </div>
            </div>
          )}

          <div className="form-group">
            <label>Notlar</label>
            <textarea
              className="form-textarea"
              value={formData.notes}
              onChange={(e) => setFormData({ ...formData, notes: e.target.value })}
              placeholder="Özel notlar, müşteri talepleri vb."
              rows={3}
            />
          </div>

          <div className="form-actions">
            <button type="button" className="btn-secondary" onClick={onCancel}>
              İptal
            </button>
            <button type="submit" className="btn-primary">
              {order ? 'Güncelle' : 'Oluştur'}
            </button>
          </div>
        </form>
      </div>
    </div>
  );
};

// Düzenleme: onWheel olayında passive özelliğini devre dışı bırakıyoruz.
const handleWheel = (e: React.WheelEvent<HTMLInputElement>) => {
    e.preventDefault();
    (e.currentTarget as HTMLInputElement).blur();
};

// Terzilik İstasyonu Form Komponenti
const TailoringStationForm: React.FC<{
  station: TailoringStation | null;
  onSave: (data: any) => void;
  onCancel: () => void;
}> = ({ station, onSave, onCancel }) => {
  const [formData, setFormData] = useState({
    name: station?.name || '',
    productName: station?.productName || '',
    plannedEmployeeCount: station?.plannedEmployeeCount || 3,
    plannedQuantity: station?.plannedQuantity || 100,
    startDate: station?.startDate ? new Date(station.startDate).toISOString().split('T')[0] : new Date().toISOString().split('T')[0],
    endDate: station?.endDate ? new Date(station.endDate).toISOString().split('T')[0] : new Date(Date.now() + 5 * 24 * 60 * 60 * 1000).toISOString().split('T')[0] // 5 gün sonra
  });

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    onSave(formData);
  };

  return (
    <div className="modal-overlay">
      <div className="modal-content" style={{ maxWidth: '500px' }}>
        <div className="modal-header">
          <h3>{station ? 'Terzilik İstasyonu Düzenle' : 'Yeni Terzilik İstasyonu'}</h3>
          <button className="close-btn" onClick={onCancel}>×</button>
        </div>

        <form onSubmit={handleSubmit}>
          <div className="form-group">
            <label>İstasyon Adı *</label>
            <input
              className="form-input"
              type="text"
              value={formData.name}
              onChange={(e) => setFormData({...formData, name: e.target.value})}
              required
            />
          </div>

          <div className="form-group">
            <label>Ürün (İsteğe Bağlı)</label>
            <select
              className="form-select"
              value={formData.productName}
              onChange={(e) => setFormData({...formData, productName: e.target.value})}
            >
              <option value="">Tümü</option>
              <option value="Nevresim">Nevresim</option>
              <option value="Yorgan">Yorgan</option>
              <option value="Yastık">Yastık</option>
              <option value="Alez">Alez</option>
            </select>
          </div>

          <div className="form-group">
            <label>Planlanan İşçi Sayısı *</label>
            <input
              className="form-input"
              type="number"
              min="1"
              value={formData.plannedEmployeeCount}
              onChange={(e) => setFormData({...formData, plannedEmployeeCount: parseInt(e.target.value)})}
              onWheel={handleWheel}
              required
            />
          </div>

          <div className="form-group">
            <label>Hedef Miktar (Adet) *</label>
            <input
              className="form-input"
              type="number"
              min="1"
              value={formData.plannedQuantity}
              onChange={(e) => setFormData({...formData, plannedQuantity: parseInt(e.target.value)})}
              onWheel={handleWheel}
              required
            />
          </div>

          <div className="form-row">
            <div className="form-group">
              <label>Başlangıç Tarihi *</label>
              <input
                className="form-input"
                type="date"
                value={formData.startDate}
                onChange={(e) => setFormData({...formData, startDate: e.target.value})}
                required
              />
            </div>

            <div className="form-group">
              <label>Bitiş Tarihi *</label>
              <input
                className="form-input"
                type="date"
                value={formData.endDate}
                onChange={(e) => setFormData({...formData, endDate: e.target.value})}
                required
              />
            </div>
          </div>

          {/* Günlük hedef hesaplama */}
          {formData.startDate && formData.endDate && formData.plannedQuantity && (
            <div className="form-group" style={{ background: '#f8f9fa', padding: '10px', borderRadius: '5px', marginTop: '10px' }}>
              <label style={{ fontWeight: 'bold', color: '#495057' }}>📊 Hesaplanan Hedefler:</label>
              <div style={{ marginTop: '5px' }}>
                <div>📅 İş Günü: <strong>{Math.max(1, (new Date(formData.endDate).getTime() - new Date(formData.startDate).getTime()) / (1000 * 60 * 60 * 24) + 1)} gün</strong></div>
                <div>🎯 Günlük Hedef: <strong>{Math.round(formData.plannedQuantity / Math.max(1, Math.ceil((new Date(formData.endDate).getTime() - new Date(formData.startDate).getTime()) / (1000 * 60 * 60 * 24)) + 1))} adet/gün</strong></div>
              </div>
            </div>
          )}

          <div className="form-actions">
            <button type="submit" className="btn-primary">Kaydet</button>
            <button type="button" className="btn-secondary" onClick={onCancel}>İptal</button>
          </div>
        </form>
      </div>
    </div>
  );
};

// Paketleme İstasyonu Form Komponenti
const PackagingStationForm: React.FC<{
  station: PackagingStation | null;
  onSave: (data: any) => void;
  onCancel: () => void;
}> = ({ station, onSave, onCancel }) => {
  const [formData, setFormData] = useState({
    name: station?.name || '',
    productName: station?.productName || '',
    plannedEmployeeCount: station?.plannedEmployeeCount || 5,
    plannedQuantity: station?.plannedQuantity || 200,
    availablePackagingTypes: station?.availablePackagingTypes || 'Kolili,Kutulu,Çantalı',
    startDate: station?.startDate ? station.startDate.split('T')[0] : new Date().toISOString().split('T')[0],
    endDate: station?.endDate ? station.endDate.split('T')[0] : new Date(Date.now() + 7 * 24 * 60 * 60 * 1000).toISOString().split('T')[0]
  });

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    onSave(formData);
  };

  return (
    <div className="modal-overlay">
      <div className="modal-content" style={{ maxWidth: '500px' }}>
        <div className="modal-header">
          <h3>{station ? 'Paketleme İstasyonu Düzenle' : 'Yeni Paketleme İstasyonu'}</h3>
          <button className="close-btn" onClick={onCancel}>×</button>
        </div>

        <form onSubmit={handleSubmit}>
          <div className="form-group">
            <label>İstasyon Adı *</label>
            <input
              className="form-input"
              type="text"
              value={formData.name}
              onChange={(e) => setFormData({...formData, name: e.target.value})}
              required
            />
          </div>

          <div className="form-group">
            <label>Ürün (İsteğe Bağlı)</label>
            <select
              className="form-select"
              value={formData.productName}
              onChange={(e) => setFormData({...formData, productName: e.target.value})}
            >
              <option value="">Tümü</option>
              <option value="Yastık">Yastık</option>
              <option value="Nevresim">Nevresim</option>
              <option value="Yorgan">Yorgan</option>
              <option value="Alez">Alez</option>
            </select>
            <small style={{color: '#666', display: 'block', marginTop: '5px'}}>
              Yastık seçildiğinde işçi paketleme türü seçecek (Kolili/Çantalı/Kutulu)
            </small>
          </div>

          <div className="form-group">
            <label>Planlanan İşçi Sayısı *</label>
            <input
              className="form-input"
              type="number"
              min="1"
              value={formData.plannedEmployeeCount}
              onChange={(e) => setFormData({...formData, plannedEmployeeCount: parseInt(e.target.value)})}
              onWheel={handleWheel}
              required
            />
          </div>

          <div className="form-group">
            <label>Hedef Paketleme (Adet) *</label>
            <input
              className="form-input"
              type="number"
              min="1"
              value={formData.plannedQuantity}
              onChange={(e) => setFormData({...formData, plannedQuantity: parseInt(e.target.value)})}
              onWheel={handleWheel}
              required
            />
          </div>

          {formData.productName === 'Yastık' && (
            <div className="form-group">
              <label>Paketleme Türü *</label>
              <select
                className="form-select"
                value={formData.availablePackagingTypes}
                onChange={(e) => setFormData({...formData, availablePackagingTypes: e.target.value})}
                required
              >
                <option value="">-- Seçiniz --</option>
                <option value="Kolili">Kolili</option>
                <option value="Kutulu">Kutulu</option>
                <option value="Çantalı">Çantalı</option>
              </select>
            </div>
          )}

          <div className="form-row">
            <div className="form-group">
              <label>Başlangıç Tarihi *</label>
              <input
                className="form-input"
                type="date"
                value={formData.startDate}
                onChange={(e) => setFormData({...formData, startDate: e.target.value})}
                required
              />
            </div>

            <div className="form-group">
              <label>Bitiş Tarihi *</label>
              <input
                className="form-input"
                type="date"
                value={formData.endDate}
                onChange={(e) => setFormData({...formData, endDate: e.target.value})}
                required
              />
            </div>
          </div>

          {/* Günlük hedef hesaplama */}
          {formData.startDate && formData.endDate && formData.plannedQuantity && (
            <div className="form-group" style={{ background: '#f8f9fa', padding: '10px', borderRadius: '5px', marginTop: '10px' }}>
              <label style={{ fontWeight: 'bold', color: '#495057' }}>📊 Hesaplanan Hedefler:</label>
              <div style={{ marginTop: '5px' }}>
                <div>📅 İş Günü: <strong>{Math.max(1, (new Date(formData.endDate).getTime() - new Date(formData.startDate).getTime()) / (1000 * 60 * 60 * 24) + 1)} gün</strong></div>
                <div>🎯 Günlük Hedef: <strong>{Math.round(formData.plannedQuantity / Math.max(1, Math.ceil((new Date(formData.endDate).getTime() - new Date(formData.startDate).getTime()) / (1000 * 60 * 60 * 24)) + 1))} adet/gün</strong></div>
              </div>
            </div>
          )}

          <div className="form-actions">
            <button type="submit" className="btn-primary">Kaydet</button>
            <button type="button" className="btn-secondary" onClick={onCancel}>İptal</button>
          </div>
        </form>
      </div>
    </div>
  );
};

// Makine Form Komponenti
const MachineForm: React.FC<{
  machine: Machine | null;
  onSave: (data: any) => void;
  onCancel: () => void;
  groups: { id: number; name: string }[];
}> = ({ machine, onSave, onCancel, groups }) => {
  const [formData, setFormData] = useState({
    name: machine?.name || '',
    code: machine?.code || '',
    model: (machine as any)?.model || 'Siemens S7-1500',
    description: (machine as any)?.description || '',
    plcIpAddress: (machine as any)?.plcIpAddress || '10.16.3.81',
    plcRack: (machine as any)?.plcRack || 0,
    plcSlot: (machine as any)?.plcSlot || 1,
    plcRunBitAddress: (machine as any)?.plcRunBitAddress || '',
    plcFaultBitAddress: (machine as any)?.plcFaultBitAddress || '',
    scheduleStartDate: machine?.scheduleStartDate || '',
    scheduleEndDate: machine?.scheduleEndDate || '',
    isPlannedToWork: typeof machine?.isPlannedToWork === 'boolean' ? machine.isPlannedToWork : true,
    groupId: (machine as any)?.groupId ?? (machine as any)?.GroupId ?? null
  });

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    onSave({ ...formData, reasonIds: [] });
  };

  return (
    <div className="modal-overlay" style={{marginTop: '200px' }}>
      <div className="modal-content" style={{ maxWidth: '600px', marginTop: '20px' }}>
        <div className="modal-header" style={{padding: 0 }}>
          <h3>{machine ? 'Makine Düzenle' : 'Yeni Makine Ekle'}</h3>
          <button className="close-btn" onClick={onCancel}>×</button>
        </div>

        <form onSubmit={handleSubmit}>
          <div className="form-row">
            <div className="form-group">
              <label>Makine Adı *</label>
              <input
                className="form-input"
                type="text"
                value={formData.name}
                onChange={(e) => setFormData({...formData, name: e.target.value})}
                required
              />
            </div>

            <div className="form-group">
              <label>Makine Kodu *</label>
              <input
                className="form-input"
                type="text"
                value={formData.code}
                onChange={(e) => setFormData({...formData, code: e.target.value})}
                required
              />
            </div>
          </div>

          <div className="form-group">
            <label>Makine Grubu *</label>
            <select
              className="form-select"
              value={formData.groupId ?? ''}
              onChange={e => setFormData({ ...formData, groupId: e.target.value ? Number(e.target.value) : null })}
              required
            >
              <option value="">Grup Seçiniz</option>
              {groups.map(group => (
                <option key={group.id} value={group.id}>{group.name}</option>
              ))}
            </select>
          </div>

          <div className="form-group">
            <label>Model</label>
            <input
              className="form-input"
              type="text"
              value={formData.model}
              onChange={(e) => setFormData({...formData, model: e.target.value})}
            />
          </div>

          <div className="form-group">
            <label>Açıklama</label>
            <textarea
              className="form-textarea"
              value={formData.description}
              onChange={(e) => setFormData({...formData, description: e.target.value})}
              rows={2}
            />
          </div>

          <div className="form-row">
            <div className="form-group">
              <label>PLC IP Adresi *</label>
              <input
                className="form-input"
                type="text"
                value={formData.plcIpAddress}
                onChange={(e) => setFormData({...formData, plcIpAddress: e.target.value})}
                placeholder="10.16.3.81"
                required
              />
            </div>

            <div className="form-group">
              <label>PLC Run Bit *</label>
              <input
                className="form-input"
                type="text"
                value={formData.plcRunBitAddress}
                onChange={(e) => setFormData({...formData, plcRunBitAddress: e.target.value})}
                placeholder="DB1.DBX0.0"
                required
              />
            </div>
             <div className="form-group">
              <label>PLC Fault Bit *</label>
              <input
                className="form-input"
                type="text"
                value={formData.plcFaultBitAddress}
                onChange={(e) => setFormData({...formData, plcFaultBitAddress: e.target.value})}
                placeholder="DB1.DBX0.0"
                required
              />
            </div>
          </div>

          <div className="form-row">
            <div className="form-group">
              <label>PLC Rack</label>
              <input
                className="form-input"
                type="number"
                value={formData.plcRack}
                onChange={(e) => setFormData({...formData, plcRack: parseInt(e.target.value)})}
              />
            </div>

            <div className="form-group">
              <label>PLC Slot</label>
              <input
                className="form-input"
                type="number"
                value={formData.plcSlot}
                onChange={(e) => setFormData({...formData, plcSlot: parseInt(e.target.value)})}
              />
            </div>
          </div>

          {/* Çalışma Planı Alanları */}
          <div className="form-row">
            <div className="form-group">
              <label>Başlangıç Tarihi</label>
              <input
                className="form-input"
                type="date"
                value={formData.scheduleStartDate}
                onChange={e => setFormData({ ...formData, scheduleStartDate: e.target.value })}
              />
            </div>
            <div className="form-group">
              <label>Bitiş Tarihi</label>
              <input
                className="form-input"
                type="date"
                value={formData.scheduleEndDate}
                onChange={e => setFormData({ ...formData, scheduleEndDate: e.target.value })}
              />
            </div>
            <div className="form-group" style={{display:'flex',alignItems:'center',marginTop:24}}>
              <label style={{marginRight:8}}>Plan Aktif mi?</label>
                <input
                  type="checkbox"
                  checked={formData.isPlannedToWork}
                  onChange={e => setFormData({ ...formData, isPlannedToWork: e.target.checked })}
                />
            </div>
          </div>

          <div className="form-actions">
            <button type="submit" className="btn-primary">Kaydet</button>
            <button type="button" className="btn-secondary" onClick={onCancel}>İptal</button>
          </div>
        </form>
      </div>
    </div>
  );
};

// Terzilik ve Paketleme Detay Modalları (AdminPanel component'inin dışında ama aynı dosyada)
// NOT: Bu modallar AdminPanel return'ünün içine taşınmalı ama şimdilik buraya ekliyoruz

export default AdminPanel;
