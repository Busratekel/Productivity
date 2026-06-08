import React, { useState, useEffect } from 'react';

import api from '../services/api';
import MachineStartWarnings from './MachineStartWarnings';
import { MachineGroupStepper } from './MachineGroupStepper';

interface Employee {
  id: number;
  name: string;
  cardNumber: string;
  department: string;
}

interface Machine {
  id: number;
  name: string;
  code: string;
  isRunning: boolean;
  assignedEmployeeId?: number;
  isConnected?: boolean;
  speed?: number;
  productionCount?: number;
  lastUpdated?: string;
  scheduleStartDate?: string;
  scheduleEndDate?: string;
  isPlannedToWork?: boolean;
  groupName?: string; // NSC veya grup adı için
}

interface WorkSession {
  id: number;
  employeeId: number;
  machineId: number;
  tailoringStationId?: number;
  packagingStationId?: number;
  workType?: string;
  productName?: string;
  packagingType?: string;
  startTime: string;
  endTime?: string;
  productionOrderId?: number;
}

interface ProductionOrder {
  id: number;
  orderCode: string;
  productName: string;
  machineId: number;
  targetQuantity: number;
  actualQuantity: number;
  status: string;
  progress: number;
}

interface TailoringStation {
  id: number;
  name: string;
  productName?: string;
  plannedEmployeeCount: number;
  currentEmployees?: number;
}

interface PackagingStation {
  id: number;
  name: string;
  productName: string;
  plannedEmployeeCount: number;
  plannedQuantity: number;
  currentEmployees?: number;
  currentQuantity?: number;
  availablePackagingTypes?: string;
  status: string;
}

// Backend PLC durumu
interface BackendPlcStatus {
  machineId: number;
  isRunning: boolean;
  isConnected: boolean;
  speed: number;
  productionCount: number;
  lastUpdated?: string;
  fault?: boolean;
}
const WorkerInterface: React.FC = () => {
  // Sayaç state'i
  const [statusText, setStatusText] = useState('');
  // Ana durumlar
  const [currentEmployee, setCurrentEmployee] = useState<Employee | null>(null);
  const [machines, setMachines] = useState<Machine[]>([]);
  const [activeSession, setActiveSession] = useState<WorkSession | null>(null);
  const [selectedMachineId, setSelectedMachineId] = useState<number | null>(null);
  
  // Race condition kontrolü için
  const loadEmployeesCounterRef = React.useRef(0);
  
  // UI durumları
  const [step, setStep] = useState<
    | 'card-menu'
    | 'work-area-selection'
    | 'dokuma-main-group'
    | 'dokuma-sub-group'
    | 'dokuma-machine-group'
    | 'machine-selection'
    | 'tailoring-selection'
    | 'packaging-selection'
    | 'order-selection'
    | 'session-active'
    | 'machine-stopped'
    | 'machine-restarted'
    | 'stop-session'
    | 'production-input'
  >('card-menu');

    const [stepBeforePopup, setStepBeforePopup] = useState<
    | 'card-menu'
    | 'work-area-selection'
    | 'dokuma-main-group'
    | 'dokuma-sub-group'
    | 'dokuma-machine-group'
    | 'machine-selection'
    | 'tailoring-selection'
    | 'packaging-selection'
    | 'order-selection'
    | 'session-active'
    | 'machine-stopped'
    | 'machine-restarted'
    | 'stop-session'
    | 'production-input'
    | null
  >(null);

  // Dokuma navigation state
  const [dokumaMainGroup, setDokumaMainGroup] = useState<string | null>(null); // 'endu' | 'evteks'
  const [dokumaSubGroup, setDokumaSubGroup] = useState<string | null>(null); // 'nsc'
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [success, setSuccess] = useState<string | null>(null);
  const [productionCount, setProductionCount] = useState<string>('');
  const [sessionStartTime, setSessionStartTime] = useState<Date | null>(null);
  const [elapsedTime, setElapsedTime] = useState<string>('00:00:00');
  
  // Üretim Emirleri
  const [availableOrders, setAvailableOrders] = useState<ProductionOrder[]>([]);
  const [selectedOrderId, setSelectedOrderId] = useState<number | null>(null);
  
  // İş Alanı Seçimi
  const [selectedWorkArea, setSelectedWorkArea] = useState<'dokuma' | 'terzilik' | 'paketleme' | null>(null);
  const [tailoringStations, setTailoringStations] = useState<TailoringStation[]>([]);
  const [packagingStations, setPackagingStations] = useState<PackagingStation[]>([]);
  const [selectedTailoringId, setSelectedTailoringId] = useState<number | null>(null);
  const [selectedPackagingId, setSelectedPackagingId] = useState<number | null>(null);
  const [selectedPackagingProduct, setSelectedPackagingProduct] = useState<string>('');
  const [selectedPackagingType, setSelectedPackagingType] = useState<string>('');
  
  // Çalışanlar - localStorage'dan başlat
  const [employees, setEmployees] = useState<Employee[]>(() => {
    try {
      const cached = localStorage.getItem('employees');
      return cached ? JSON.parse(cached) : [];
    } catch {
      return [];
    }
  });
  // Backend'den açık eventleri periyodik çek (2sn'de bir)
  useEffect(() => {
    const fetchOpenEvents = async () => {
      try {
        const res = await fetch('http://localhost:7001/api/machineevents/open');
        if (!res.ok) return;
        const data = await res.json();
        // Sadece reason'ı null olan ve 1 dakikası dolmuş eventler popup adayıdır
        const now = Date.now();
        const pending: PendingStopReason[] = data
          .filter((ev: any) => {
            if (ev.reason != null) return false;
            const start = new Date(ev.startTime).getTime();
            return (now - start) >= 60000; // 1 dakika geçtiyse
          })
          .map((ev: any) => ({
            eventId: ev.eventId,
            machineId: ev.machineId,
            timestamp: new Date(ev.startTime).getTime()
          }));
        setPendingStopReasons(pending);
        setOpenMachineEvents(pending);
      } catch {}
    };
    fetchOpenEvents();
    const interval = setInterval(fetchOpenEvents, 2000);
    return () => clearInterval(interval);
  }, []);

  // YENİ: Bekleyen duruş sebepleri (eventId, machineId, timestamp)
  type PendingStopReason = { eventId: number; machineId: number; timestamp: number };
  const [pendingStopReasons, setPendingStopReasons] = useState<PendingStopReason[]>([]);

  // Makine duruş teyit (debounce) durumu - HER MAKİNE İÇİN AYRI
  const [machineStopStates, setMachineStopStates] = useState<Record<number, {
    prevIsRunning: boolean | null;
    stopConfirmCount: number;
  }>>({});
  
  // Duruş bağlamı: makine (PLC) ya da çalışan (kart)
  const [stopMode, setStopMode] = useState<'machine' | 'employee'>('employee');

  // Açık makine eventleri (eventId, machineId, timestamp)
  const [openMachineEvents, setOpenMachineEvents] = useState<PendingStopReason[]>([]);
  // Sadece atanmış makineye ait eventler
  const assignedMachineId = localStorage.getItem('assignedMachineId');
  const filteredOpenMachineEvents =
    !assignedMachineId || assignedMachineId === 'null' || assignedMachineId === ''
      ? openMachineEvents
      : openMachineEvents.filter(ev => String(ev.machineId) === String(assignedMachineId));
 console.log('assignedMachineId', assignedMachineId);
console.log('openMachineEvents', openMachineEvents);
console.log('filteredOpenMachineEvents', filteredOpenMachineEvents);
  // Popup overlay açıkken body scroll'unu engelle
  useEffect(() => {
    // Hem duruş sebebi popup'ı hem de MachineStartWarnings popup'ı DOM'da mı?
    const checkPopups = () => {
      const warningPopup = document.querySelector('.machine-start-warning-popup');
      if (openMachineEvents.length > 0 || warningPopup) {
        document.body.style.overflow = 'hidden';
      } else {
        document.body.style.overflow = '';
      }
    };
    checkPopups();
    // MachineStartWarnings popup'ı DOM'dan kalkınca da kontrol et
    const observer = new MutationObserver(checkPopups);
    observer.observe(document.body, { childList: true, subtree: true });
    return () => {
      document.body.style.overflow = '';
      observer.disconnect();
    };
  }, [openMachineEvents.length]);
  // Çalışanın son çalıştığı makineyi hatırla (kişisel mola dönüşü için)
  const [lastMachineByEmployee, setLastMachineByEmployee] = useState<Record<number, number>>({});
  // Aktif session'lar (tüm çalışanlar)
  const [activeSessions, setActiveSessions] = useState<any[]>([]);

  // Çalışanların aktif mesai durumunu kontrol et
  const getEmployeeStatus = (employee: Employee) => {
    const session = activeSessions.find(s => (s.employeeId ?? s.EmployeeId) === employee.id);
    if (session) {
      const machineId = session.machineId ?? session.MachineId;
      const mac = machines.find(m => m.id === machineId);
      return { isActive: true, machineName: mac?.name ?? '', machineId };
    }
    return { isActive: false, machineName: null, machineId: null };
  };

  // Sayaç güncelleme fonksiyonu
  const updateElapsedTime = () => {
    if (sessionStartTime) {
      const now = new Date();
      const diff = now.getTime() - sessionStartTime.getTime();
      const hours = Math.floor(diff / (1000 * 60 * 60));
      const minutes = Math.floor((diff % (1000 * 60 * 60)) / (1000 * 60));
      const seconds = Math.floor((diff % (1000 * 60)) / 1000);
      setElapsedTime(`${hours.toString().padStart(2, '0')}:${minutes.toString().padStart(2, '0')}:${seconds.toString().padStart(2, '0')}`);
    }
  };
  
  {filteredOpenMachineEvents.length > 0 ? (
    <div
      style={{
        position: 'fixed',
        top: 0,
        left: 0,
        width: '100vw',
        height: '100vh',
        backgroundColor: 'rgba(0,0,0,0.85)',
        zIndex: 9999,
        display: 'flex',
        justifyContent: 'center',
        alignItems: 'flex-start',
        overflowY: 'auto',
        pointerEvents: 'auto',
      }}
    >
      <div
        style={{
          display: 'flex',
          flexWrap: 'wrap',
          gap: '32px',
          justifyContent: 'center',
          alignItems: 'flex-start',
          maxWidth: '95vw',
          width: 'auto',
          minHeight: '100vh',
          overflow: 'visible',
          pointerEvents: 'none',
        }}
      >
        {filteredOpenMachineEvents.length > 0 && filteredOpenMachineEvents
          .map((pending) => (
          <div
            key={pending.eventId}
            className="stop-reasons mandatory-popup"
            style={{
              backgroundColor: '#fff',
              padding: '40px',
              borderRadius: '15px',
              maxWidth: '500px',
              minWidth: '340px',
              width: '100%',
              boxShadow: '0 0 50px rgba(255, 0, 0, 0.5)',
              border: '3px solid #ff6b6b',
              margin: 0,
              display: 'flex',
              flexDirection: 'column',
              alignItems: 'center',
              pointerEvents: 'auto',
              zIndex: 10000,
              maxHeight: '90vh',
              overflowY: 'auto',
            }}
          >
            <h2 style={{ fontSize: '32px', marginBottom: '20px', color: '#ff6b6b' }}>
              ⚠️ ZORUNLU: Duruş Sebebi Seçin! (Event #{pending.eventId})
            </h2>
            {/* Makine çalışıyorsa KIRMIZI UYARI */}
            {machines.find(m => m.id === pending.machineId)?.isRunning && (
              <div
                style={{
                  backgroundColor: '#ff6b6b',
                  color: 'white',
                  padding: '15px',
                  borderRadius: '8px',
                  marginBottom: '20px',
                  fontWeight: 'bold',
                  fontSize: '18px',
                  animation: 'pulse 1s infinite'
                }}
              >
                      🚨 MAKİNE HALA ÇALIŞIYOR! 🚨<br/>
                      Lütfen duruş sebebini seçin!
                    </div>
                  )}
                  <p style={{ fontSize: '20px', marginBottom: '10px' }}>
                    Makine: <strong>{machines.find(m => m.id === pending.machineId)?.name}</strong>
                  </p>
                  <p style={{ color: '#666', marginBottom: '30px' }}>
                    Sistem kilitli - Duruş sebebi seçmeden devam edemezsiniz!
                  </p>
                  {/* Show breakdown reasons based on machine group (NSC or not) */}
                  {(() => {
                    const machine = machines.find(m => m.id === pending.machineId);
                    let groupName = '';
                    if (machine && (machine as any).groupName) {
                      groupName = (machine as any).groupName;
                    } else if (machine && machine.name && machine.name.toLowerCase().includes('nsc')) {
                      groupName = 'NSC';
                    }

                    // NSC-specific reasons
                    const nscReasons = [
                      { label: '🔧 Makine Arızası', value: 'Makine Arızası' },
                      { label: '🧵 İplik Değişimi', value: 'İplik Değişimi' },
                      { label: '📋 Üretim Planı Değişikliği', value: 'Üretim Planı Değişikliği' },
                      { label: '☕ Operatör Molası', value: 'Operatör Molası' },
                      { label: '🔄 Ürün Değişimi', value: 'Ürün Değişimi' },
                      { label: '🛑 Tıkanma', value: 'Tıkanma' },
                      { label: '🧶 Elyaf Sarma', value: 'Elyaf Sarma' }
                    ];
                    // Standard reasons
                    const stdReasons = [
                      { label: '🔧 Makine Arızası', value: 'Makine Arızası' },
                      { label: '🧵 İplik Değişimi', value: 'İplik Değişimi' },
                      { label: '📋 Üretim Planı Değişikliği', value: 'Üretim Planı Değişikliği' },
                      { label: '☕ Operatör Molası', value: 'Operatör Molası' }
                    ];
                    // NSC ile başlayan tüm grup adları için özel sebepler
                    const isNSC = /^nsc/i.test(groupName.trim());
                    const reasons = isNSC ? nscReasons : stdReasons;
                    return (
                      <div
                        className="reason-buttons"
                        style={{
                          display: 'grid',
                          gridTemplateColumns: '1fr 1fr',
                          gap: '15px',
                          width: '100%',
                          maxWidth: 420,
                          margin: '0 auto',
                          overflowY: 'auto',
                          maxHeight: 350,
                        }}
                      >
                        {reasons.map(r => (
                          <button
                            key={r.value}
                            className="reason-btn"
                            tabIndex={0}
                            onClick={() => { handleStopReason(r.value, pending); }}
                            onKeyDown={e => { if (e.key === 'Enter' || e.key === ' ') { handleStopReason(r.value, pending); }}}
                            style={{ fontSize: '18px', padding: '20px', pointerEvents: 'auto' }}
                          >
                            {r.label}
                          </button>
                        ))}
                      </div>
                    );
                  })()}
                  <p style={{ marginTop: '20px', fontSize: '14px', color: '#999', textAlign: 'center' }}>
                    ⚠️ Bu popup sayfa yenilense bile kapanmaz
                  </p>
                </div>
              ))}
            </div>
          </div>
        ) : null}

  // Sayaç başlatma
  useEffect(() => {
    let interval: number;
    if (sessionStartTime && step === 'session-active') {
      interval = setInterval(updateElapsedTime, 1000);
    }
    return () => {
      if (interval) clearInterval(interval);
    };
  }, [sessionStartTime, step]);

  useEffect(() => {
    // Component mount olduğunda ilk yüklemeyi yap
    loadMachines();
    loadPLCData();
    loadEmployees();
    syncActiveSessions();
    
    // periyodik senkron
    const interval1 = setInterval(loadPLCData, 2000);
    const interval2 = setInterval(syncActiveSessions, 5000);
    
    return () => {
      clearInterval(interval1); 
      clearInterval(interval2); 
    };
  }, []);

  // NOT: Ekstra polling kaldırıldı - ana useEffect'teki 1 saniye yeterli

  // TÜM MAKİNELERİ TAKİP ET - Operatör Ekranı Mantığı (Makine Bazlı)
  const machinesRef = React.useRef<Machine[]>([]);
  const machineStopStatesRef = React.useRef(machineStopStates);
  const openMachineEventsRef = React.useRef(openMachineEvents);
  const stepRef = React.useRef(step);
  const activeSessionsRef = React.useRef(activeSessions);
  const activeSessionRef = React.useRef(activeSession);
  
  // Sadece machines state değiştiğinde ref'i güncelle
  React.useEffect(() => {
    machinesRef.current = machines;
  }, [machines]);
  
  machineStopStatesRef.current = machineStopStates;
  openMachineEventsRef.current = openMachineEvents;
  stepRef.current = step;
  activeSessionsRef.current = activeSessions;
  activeSessionRef.current = activeSession;
  
  useEffect(() => {
    // BASIT MANTIK: Sadece aktif oturumu olan makineleri takip et
    const interval = setInterval(() => {
      const currentMachines = machinesRef.current;
      const currentStates = machineStopStatesRef.current;
      const currentOpenEvents = openMachineEventsRef.current;
      
      if (currentMachines.length === 0) return;
      
      currentMachines.forEach(machine => {
        const machineId = machine.id;
        const currentRunning = !!machine.isRunning;
        const machineState = currentStates[machineId] || { prevIsRunning: null };

        // İlk durum kaydı
        if (machineState.prevIsRunning === null) {
          if (machine.isRunning === undefined) return;
          setMachineStopStates(prev => ({
            ...prev,
            [machineId]: { prevIsRunning: currentRunning, stopConfirmCount: 0 }
          }));
          return;
        }

        // SADECE: Çalışıyordu → Durdu
        if (machineState.prevIsRunning === true && currentRunning === false) {
          const now = Date.now();
          // 1 dakika beklemeden event başlatılırken reason 'Tanımsız Duruş' olarak gönder, hemen kapat
          // Makine tekrar çalışmazsa 1 dakika sonra popup açılacak
          let eventIdTemp = null;
          fetch('http://localhost:7001/api/machineevents/start', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ 
              MachineId: machineId,
              EventType: 5, // 5 = DateTime.Now (yeni)
              Description: null,
              Reason: null // Başlangıçta reason null gönder
            })
          })
            .then(res => res.json())
            .then(async data => {
              const eventId = data.id;
              eventIdTemp = eventId;
              // 1 dakika bekle, makine tekrar çalışmazsa popup aç
              setTimeout(async () => {
                // Makine tekrar çalıştıysa popup açma
                const currentMachines = machinesRef.current;
                const machine = currentMachines.find(m => m.id === machineId);
                if (machine && machine.isRunning) {
                  // Event zaten kapatıldı
                  return;
                }
                // Event süresi gerçekten 1 dakikadan kısa mı?
                const nowTimeout = Date.now();
                const elapsed = (nowTimeout - now) / 1000;
                if (elapsed < 60) {
                  // Otomatik kapat, reason Tanımsız Duruş yap
                  await fetch('http://localhost:7001/api/machineevents/update-reason', {
                    method: 'POST',
                    headers: { 'Content-Type': 'application/json' },
                    body: JSON.stringify({ machineId, eventId, reason: 'Tanımsız Duruş' })
                  });
                  await fetch('http://localhost:7001/api/machineevents/end', {
                    method: 'POST',
                    headers: { 'Content-Type': 'application/json' },
                    body: JSON.stringify({ machineId, eventId })
                  });
                  return;
                }
                // 1 dakika üstü ise popup aç
                const pendingReason = { eventId, machineId, timestamp: now };
                setPendingStopReasons(prev => [...prev, pendingReason]);
                setOpenMachineEvents(prev => [...prev, pendingReason]);
                setStopMode('machine');
                setStepBeforePopup(step);
                setStep('machine-stopped');
                setSelectedMachineId(machineId);
                // Makineyi kilitle (sebep seçilmeden)
                try {
                  await fetch(`http://localhost:7001/api/plc/set-machine-lock?machineId=${machineId}&value=true`, { method: 'POST' });
                } catch (err) {
                  console.error('Makine kilitleme hatası:', err);
                }
              }, 60000);
              // 1 dakika içinde makine tekrar çalışırsa event hemen kapatılır
              // (Makine tekrar çalıştığında event kapatma kodu zaten mevcut)
            })
            .catch(err => console.error('MachineEvent oluşturma hatası:', err));
          setMachineStopStates(prev => ({
            ...prev,
            [machineId]: { prevIsRunning: false, stopConfirmCount: 0 }
          }));
          return;
        }
    
        // Tekrar başladı
        if (currentRunning === true && machineState.prevIsRunning === false) {
          const machine = currentMachines.find(m => m.id === machineId);
          const machineName = machine?.name || `Makine ${machineId}`;
          // Tüm pendingReason'ları kontrol et (aynı makinede birden fazla event olabilir)
          pendingStopReasons.forEach(async pending => {
            if (pending.machineId === machineId) {
              const elapsedSeconds = (Date.now() - pending.timestamp) / 1000;
              let autoReason = null;
              if (elapsedSeconds < 60) {
                autoReason = 'Tanımsız Duruş';
              } else {
                autoReason = 'Sebep Seçilemedi';
              }
              // Reason güncelle
              try {
                const res = await fetch('http://localhost:7001/api/machineevents/update-reason', {
                  method: 'POST',
                  headers: { 'Content-Type': 'application/json' },
                  body: JSON.stringify({ 
                    machineId,
                    eventId: pending.eventId,
                    reason: autoReason
                  })
                });
                if (res.ok || res.status === 404) {
                  // Event kapat
                  await fetch('http://localhost:7001/api/machineevents/end', {
                    method: 'POST',
                    headers: { 'Content-Type': 'application/json' },
                    body: JSON.stringify({ machineId, eventId: pending.eventId })
                  });
                  // eventId ile sil
                  setOpenMachineEvents(prev => prev.filter(ev => ev.eventId !== pending.eventId));
                  setPendingStopReasons(prev => prev.filter(ev => ev.eventId !== pending.eventId));
                  setSuccess(`${machineName} tekrar çalışmaya başladı! ✅`);
                      setTimeout(() => setSuccess(null), 5000);
                } else {
                  setError('Duruş sebebi güncellenemedi!');
                }
              } catch (err) {
                setError('MachineEvent güncelleme/kapatma hatası!');
                console.error('MachineEvent güncelleme/kapatma hatası:', err);
              }
            }
          });
          setMachineStopStates(prev => ({
            ...prev,
            [machineId]: { prevIsRunning: true, stopConfirmCount: 0 }
          }));
        }
      });
    }, 1000);
    
    return () => clearInterval(interval);
  }, []);


  const loadMachines = async () => {
    try {
      const res = await fetch('http://localhost:7001/api/machines');
      if (res.ok) {
        const data = await res.json();
        setMachines(data);
        // YENİ: Bekleyen duruş sebepleri varsa popup'ları aç
        let allPending: PendingStopReason[] = [];
        try {
          allPending = JSON.parse(localStorage.getItem('pendingStopReasons') || '[]');
          // SADECE assignedMachineId'ye ait eventleri bırak
          const assignedMachineId = localStorage.getItem('assignedMachineId');
          allPending = allPending.filter(ev => String(ev.machineId) === String(assignedMachineId));
        } catch {}
        setPendingStopReasons(allPending);
        setOpenMachineEvents(allPending);
      } else {
        console.error('❌ Makine API hatası:', res.status);
      }
    } catch (err) {
      console.error('❌ Makine yükleme hatası:', err);
    }
  };

  const loadEmployees = async () => {
    // Her çağrıda counter'ı artır
    const currentCall = ++loadEmployeesCounterRef.current;
    
    try {
      const res = await fetch('http://localhost:7001/api/employees');
      if (res.ok) {
        const data = await res.json();
        
        // Sadece en son çağrı state'i güncellesin
        if (currentCall === loadEmployeesCounterRef.current) {
          setEmployees(data);
          // localStorage'a kaydet
          try {
            localStorage.setItem('employees', JSON.stringify(data));
          } catch (e) {
            console.error('localStorage kayıt hatası:', e);
          }
        }
      }
    } catch (err: any) {
      console.error('Çalışanlar yüklenirken hata:', err?.message || err);
    }
  };

  const syncActiveSessions = async () => {
    try {
      const res = await fetch('http://localhost:7001/api/worksessions/active');
      if (res.ok) {
        const sessions = await res.json();
        setActiveSessions(sessions);
        
        // Eğer currentEmployee varsa, onun aktif session'ını activeSession state'ine yükle
        if (currentEmployee) {
          const mySession = sessions.find((s: any) => 
            (s.employeeId ?? s.EmployeeId) === currentEmployee.id && 
            (s.endTime ?? s.EndTime) == null
          );
          if (mySession) {
            setActiveSession({
              id: mySession.id ?? mySession.Id,
              employeeId: mySession.employeeId ?? mySession.EmployeeId,
              machineId: mySession.machineId ?? mySession.MachineId,
              startTime: mySession.startTime ?? mySession.StartTime,
              productionOrderId: mySession.productionOrderId ?? mySession.ProductionOrderId
            });
          }
        }
      }
    } catch (err) {
      console.error('Active sessions sync hatası:', err);
    }
  };

  const loadPLCData = async () => {
    try {
      const res = await fetch('http://localhost:7001/api/plc/machines');
      if (!res.ok) return;
      const plcData: BackendPlcStatus[] = await res.json();
      
      setMachines(prevMachines => {
        // Eğer makine listesi boşsa, tekrar yükle
        if (prevMachines.length === 0) {
          loadMachines();
          return prevMachines;
        }
        
        return prevMachines.map(machine => {
          const plcMachine = plcData.find(p => p.machineId === machine.id);
          if (plcMachine) {
            return {
              ...machine,
              isRunning: plcMachine.isRunning,
              isConnected: plcMachine.isConnected,
              speed: plcMachine.speed,
              productionCount: plcMachine.productionCount,
              lastUpdated: plcMachine.lastUpdated
            };
          }
          return machine;
        });
      });
    } catch (err) {
      console.error('PLC verisi alınamadı:', err);
    }
  };

  const handleCardLogin = async (cardNumber: string, password: string) => {
    let employee = employees.find(emp => emp.cardNumber === cardNumber);
    try {
      const clockInRes = await fetch('http://localhost:7001/api/employeeclockins/clock-in', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ cardNumber, password })
      });
      if (clockInRes.ok) {
        const clockInData = await clockInRes.json();
        // Başarılı girişte ilgili employee'yi bul
        if (!employee) {
          employee = employees.find(emp => emp.cardNumber === cardNumber);
        }
      } else {
        const errData = await clockInRes.json();
        setError(errData.error || 'Giriş başarısız');
        return;
      }
    } catch (err) {
      setError('ClockIn kaydedilemedi');
      console.error('ClockIn kaydedilemedi:', err);
      return;
    }

    if (!employee) return;

    // Çalışanın açık WorkerEvent'i (mola, ihtiyaç molası vs.) var mı kontrol et
    let hasActiveWorkerEvent = false;
    try {
      const res = await fetch(`http://localhost:7001/api/workerevents/active/${employee.id}`);
      if (res.ok) {
        const events = await res.json();
        if (Array.isArray(events) && events.length > 0) {
          hasActiveWorkerEvent = true;
        }
      }
    } catch {}

    // Çalışanın aktif oturumu var mı? API'den senkronize edilen activeSessions üzerinden kontrol
    const active = activeSessions.find(s => (s.employeeId ?? s.EmployeeId) === employee.id && (s.endTime ?? s.EndTime) == null);

    setCurrentEmployee(employee);
    setError(null);
    if (hasActiveWorkerEvent) {
      // Açık event varsa, iş alanı/makine seçimine yönlendir (kesinlikle session-active ekranına geçme)
      setSuccess(`Moladasınız, yeni makine veya iş alanı seçebilirsiniz.`);
      setStep('work-area-selection');
      return;
    }
    if (active) {
      // Aktif oturum varsa session-active ekranına git (mesaiyi duraklat veya bitir seçenekleri)
      const machineId = active.machineId ?? active.MachineId;
      setSelectedMachineId(machineId);
      setActiveSession({
        id: active.id ?? active.Id,
        employeeId: employee.id,
        machineId: machineId,
        startTime: (active.startTime ?? active.StartTime) || new Date().toISOString(),
        productionOrderId: active.productionOrderId ?? active.ProductionOrderId
      });
      setSessionStartTime(new Date(active.startTime ?? active.StartTime));
      setSuccess(`${employee.name}, aktif mesainiz devam ediyor - ${machines.find(m => m.id === machineId)?.name || 'Makine'}`);
      setStep('session-active');
      return;
    }
    // Aktif mesai yok: iş alanı seçimine yönlendir
    setSuccess(`Hoş geldiniz, ${employee.name}! Hangi alanda çalışacaksınız?`);
    setStep('work-area-selection');
  };

  // İş alanı seçimi
  const handleWorkAreaSelect = async (workArea: 'dokuma' | 'terzilik' | 'paketleme') => {
    setSelectedWorkArea(workArea);
    setError(null);

    if (workArea === 'dokuma') {
      setSuccess('Alan seçin...');
      setStep('dokuma-main-group');
    } else if (workArea === 'terzilik') {
      // Terzilik istasyonlarını yükle
      try {
        const response = await fetch('http://localhost:7001/api/tailoringstations');
        const data = await response.json();
        setTailoringStations(data);
        setSuccess('Terzilik istasyonu seçin...');
        setStep('tailoring-selection');
      } catch (err) {
        setError('Terzilik istasyonları yüklenemedi');
      }
    } else if (workArea === 'paketleme') {
      // Paketleme istasyonlarını yükle
      try {
        const response = await fetch('http://localhost:7001/api/packagingstations');
        const data = await response.json();
        // Sadece aktif (InProgress) veya planlanan (Planned) istasyonları göster
        const activeStations = data.filter((s: any) => 
          s.status === 'Planned' || s.status === 'InProgress'
        );
        setPackagingStations(activeStations);
        setSuccess('Paketleme istasyonu seçin...');
        setStep('packaging-selection');
      } catch (err) {
        setError('Paketleme istasyonları yüklenemedi');
      }
    }
  };

  const handleMachineSelect = async (machineId: number) => {
    if (!currentEmployee) return;
    
    // Eğer çalışan zaten bu makinede aktifse, doğrudan durdurma akışına al
    const active = activeSessions.find(s => (s.employeeId ?? s.EmployeeId) === currentEmployee.id && (s.endTime ?? s.EndTime) == null);
    if (active && (active.machineId ?? active.MachineId) === machineId) {
      setSelectedMachineId(machineId);
      setStep('stop-session');
      setSuccess(`${currentEmployee.name}, ${machines.find(m => m.id === machineId)?.name} makinesinde zaten aktif mesainiz var. Mesaiyi durdurmak ister misiniz?`);
      return;
    }
    
    // Makineyi seç ve aktif emirleri yükle
    setSelectedMachineId(machineId);
    await loadOrdersForMachine(machineId);
    setStep('order-selection');
  };

  // Makine için aktif/planlanan emirleri yükle
  const loadOrdersForMachine = async (machineId: number) => {
    setLoading(true);
    try {
      const response = await fetch(`http://localhost:7001/api/productionorders?machineId=${machineId}`);
      if (!response.ok) throw new Error('Emirler yüklenemedi');
      const data = await response.json();
      // Sadece Planned ve InProgress emirleri göster
      const activeOrders = data.filter((o: ProductionOrder) => 
        o.status === 'Planned' || o.status === 'InProgress'
      );
      setAvailableOrders(activeOrders);
    } catch (err: any) {
      setError(err.message);
      setAvailableOrders([]);
    } finally {
      setLoading(false);
    }
  };

  // Emir seçimi yapıldıktan sonra oturumu başlat
  const handleOrderSelect = (orderId: number | null) => {
    setSelectedOrderId(orderId);
    if (selectedMachineId) {
      startSession(selectedMachineId, orderId);
      setStep('session-active');
    }
  };

  // Terzilik istasyonu seçimi
  const handleTailoringSelect = async (stationId: number) => {
    setSelectedTailoringId(stationId);
    setSuccess('İş başlatılıyor...');
    
    // TailoringStation'dan productName'i al
    const station = tailoringStations.find(s => s.id === stationId);
    const productName = station?.productName || null;
    
    await startWorkSession('terzilik', null, stationId, null, null, null, productName);
  };

  // Paketleme istasyonu seçimi
  const handlePackagingSelect = async (stationId: number) => {
    setSelectedPackagingId(stationId);
    setSuccess('İş başlatılıyor...');
    
    // PackagingStation'dan productName ve packagingType'ı al
    const station = packagingStations.find(s => s.id === stationId);
    const productName = station?.productName || null;
    const packagingType = station?.availablePackagingTypes || null;
    
    await startWorkSession('paketleme', null, null, stationId, packagingType, null, productName);
  };

  // Genel iş başlatma fonksiyonu
  const startWorkSession = async (
    workType: 'dokuma' | 'terzilik' | 'paketleme',
    machineId: number | null = null,
    tailoringStationId: number | null = null,
    packagingStationId: number | null = null,
    packagingType: string | null = null,
    productionOrderId: number | null = null,
    productName: string | null = null
  ) => {
    if (!currentEmployee) return;

    setLoading(true);
    try {
      const newSession: WorkSession = {
        id: Math.floor(Math.random() * 1000),
        employeeId: currentEmployee.id,
        machineId: machineId || 0,
        tailoringStationId: tailoringStationId || undefined,
        packagingStationId: packagingStationId || undefined,
        workType: workType.charAt(0).toUpperCase() + workType.slice(1), // "Dokuma", "Terzilik", "Paketleme"
        productName: productName || undefined,
        packagingType: packagingType || undefined,
        startTime: new Date().toISOString(),
        productionOrderId: productionOrderId || undefined
      };
      
      setActiveSession(newSession);
      setSessionStartTime(new Date());
      
      let areaName = '';
      if (workType === 'dokuma') {
        areaName = machines.find(m => m.id === machineId)?.name || '';
      } else if (workType === 'terzilik') {
        areaName = tailoringStations.find(s => s.id === tailoringStationId)?.name || '';
      } else if (workType === 'paketleme') {
        areaName = `${packagingStations.find(s => s.id === packagingStationId)?.name} (${packagingType})` || '';
      }
      
      setSuccess(`İş başlatıldı: ${areaName} - ${new Date().toLocaleTimeString('tr-TR')}`);
      
      // Gerçek API çağrısı - backend'den dönen session'ı kullan
      try {
        const apiRes = await fetch('http://localhost:7001/api/worksessions/start', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({
            employeeId: currentEmployee.id,
            machineId: machineId,
            tailoringStationId: tailoringStationId,
            packagingStationId: packagingStationId,
            workType: workType.charAt(0).toUpperCase() + workType.slice(1), // "Dokuma", "Terzilik", "Paketleme"
            productName: productName,
            packagingType: packagingType,
            productionOrderId: productionOrderId
          })
        });
        
        if (apiRes.ok) {
          const realSession = await apiRes.json();
          // Gerçek session'ı tam olarak kullan
      setActiveSession({
            id: realSession.id,
            employeeId: currentEmployee.id,
            machineId: machineId || 0,
            tailoringStationId: tailoringStationId || undefined,
            packagingStationId: packagingStationId || undefined,
            workType: realSession.workType,
            productName: realSession.productName,
            packagingType: packagingType || undefined,
            startTime: realSession.startTime,
            productionOrderId: productionOrderId || undefined
          });
        }
      } catch (apiError) {
        console.error('API Error:', apiError);
      }
      
      // 4 sn sonra otomatik giriş ekranına dön (oturum devam eder - SADECE UI temizle)
      setTimeout(() => {
        setCurrentEmployee(null);
        if (stepBeforePopup) {
        setStep(stepBeforePopup);
        setStepBeforePopup(null);
      } else {
        setStep('card-menu');
      }
        setSuccess('Kart giriş ekranına dönüldü. Mesai devam ediyor.');
        // activeSession'ı TEMİZLEME - oturum devam ediyor!
      }, 4000);
      
      setStep('session-active');
    } catch (error) {
      setError('İş başlatılamadı');
    } finally {
      setLoading(false);
    }
  };

  const startSession = async (machineId: number, productionOrderId: number | null = null) => {
    if (!currentEmployee) return;

    setLoading(true);
    try {
      // Eğer başka makinede aktif mesai varsa onu temizle
      setMachines(prev => prev.map(machine => {
        if (machine.assignedEmployeeId === currentEmployee.id && machine.id !== machineId) {
          // Sadece assignedEmployeeId temizle (isRunning'i değiştirme - PLC'den gelecek!)
          return { ...machine, assignedEmployeeId: undefined };
        }
        return machine;
      }));

      // Gerçek API çağrısı - WorkSession başlat ve backend'den dönen session'ı kullan
      let realSession: WorkSession | null = null;
      try {
        const apiRes = await fetch('http://localhost:7001/api/worksessions/start', {
          method: 'POST',
          headers: {
            'Content-Type': 'application/json',
          },
          body: JSON.stringify({
            employeeId: currentEmployee.id,
            machineId: machineId,
            workType: 'Dokuma',
            productName: null,
            packagingType: null,
            tailoringStationId: null,
            packagingStationId: null,
            productionOrderId: productionOrderId
          })
        });

        if (apiRes.ok) {
          const backendSession = await apiRes.json();
          realSession = {
            id: backendSession.id,
            employeeId: currentEmployee.id,
            machineId: machineId,
            startTime: backendSession.startTime,
            productionOrderId: productionOrderId || undefined
          };
          setActiveSession(realSession);
          setSessionStartTime(new Date(backendSession.startTime));
          const orderInfo = productionOrderId 
            ? ` - Emir: ${availableOrders.find(o => o.id === productionOrderId)?.orderCode}` 
            : ' - Emirsiz çalışma';
          setSuccess(`Mesai başlatıldı: ${machines.find(m => m.id === machineId)?.name}${orderInfo} - StartTime: ${new Date().toLocaleTimeString('tr-TR')}`);
          setLastMachineByEmployee(prev => ({ ...prev, [currentEmployee.id]: machineId }));
          // Makineyi çalışan atanmış olarak güncelle (isRunning'i değiştirme - PLC'den gelecek!)
          setMachines(prev => prev.map(machine => 
            machine.id === machineId 
              ? { ...machine, assignedEmployeeId: currentEmployee.id }
              : machine
          ));
          // 4 sn sonra otomatik giriş ekranına dön (oturum devam eder - SADECE UI temizle)
          setTimeout(() => {
            setCurrentEmployee(null);
            if (stepBeforePopup) {
            setStep(stepBeforePopup);
            setStepBeforePopup(null);
          } else {
            setStep('card-menu');
          }
            setSuccess('Kart giriş ekranına dönüldü. Mesai devam ediyor.');
            // activeSession'ı TEMİZLEME - oturum devam ediyor!
          }, 4000);
        } else {
          // Hata durumunda backend'den gelen mesajı ekranda uyarı olarak göster
          let errorMsg = 'Vardiya saati bittiği için mesai başlatılamadı.';
          try {
            const errJson = await apiRes.json();
            if (errJson && errJson.message) errorMsg = errJson.message;
          } catch {}
          setError(errorMsg);
          setLoading(false);
          return;
        }
      } catch (apiError) {
        console.error('API Error:', apiError);
        setError('Mesai başlatılırken teknik bir hata oluştu.');
        setLoading(false);
        return;
      }
    } finally {
      setLoading(false);
    }
  };

  const handleMachineStop = () => {
    if (!activeSession) return;
    
    setStopMode('machine');
    setSelectedMachineId(activeSession.machineId);
    setStep('machine-stopped');
    // isRunning'i değiştirme - PLC'den gelecek!
  };


  // Çoklu popup ve eventId desteği
  const handleStopReason = async (reason: string, pending?: { eventId: number; machineId: number; timestamp: number }) => {
    // Kilit açma işlemi backend tarafından otomatik yapılacak. Frontend'den doğrudan PLC'ye komut gönderilmiyor.
    setSuccess(`Durdurma sebebi: ${reason} - Zaman: ${new Date().toLocaleTimeString('tr-TR')}`);

    // Eğer pending parametresi varsa (eventId geldiyse), makine durduysa reason 'Makine durdu' olmalı
    let finalReason = reason;
    if (pending && pending.eventId) {
      // Makine durduğunda çalışan da durur, reason 'Makine durdu' olmalı
      finalReason =  `${reason}`;
      try {
        const res = await fetch(`http://localhost:7001/api/machineevents/update-reason`, {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({ 
            machineId: pending.machineId,
            eventId: pending.eventId,
            reason: finalReason
          })
        });
        if (!res.ok && res.status !== 404) {
          setError('Duruş sebebi kaydedilemedi!');
          return;
        }
        // Başarıyla kaydedildiyse veya 404 ise popup'ı kapat
        setPendingStopReasons(prev => prev.filter(ev => ev.eventId !== pending.eventId));
        setOpenMachineEvents(prev => prev.filter(ev => ev.eventId !== pending.eventId));
        if (stepBeforePopup) {
        setStep(stepBeforePopup);
        setStepBeforePopup(null);
      } else {
        setStep('card-menu');
      }
      } catch (apiError) {
        setError('Duruş sebebi kaydedilemedi!');
        console.error('API Error (machine event start):', apiError);
      }
      return;
    }

    // Çalışan kaynaklı durdurma
    if (stopMode === 'employee') {
      // Kişisel mola/İhtiyaç → WorkerEvent başlat
      if (currentEmployee && (reason === 'Kişisel Mola' || reason === 'İhtiyaç Molası')) {
        try {
          const eventType = reason === 'Kişisel Mola' ? 2 : 4; // WorkerEventType enum: 2=KisiselMola, 4=IhtiyacMolasi
          await fetch('http://localhost:7001/api/workerevents/start', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ 
              employeeId: currentEmployee.id, 
              eventType, 
              reason: finalReason, // Reason ekle
              description:  "Çalışan çalışmayı durdurdu" 
            })
          });
        } catch (apiError) {
          console.error('API Error (worker event start):', apiError);
        }
        setActiveSession(null);
        await syncActiveSessions();
        if (stepBeforePopup) {
        setStep(stepBeforePopup);
        setStepBeforePopup(null);
      } else {
        setStep('card-menu');
      }
        return;
      }

      // Diğer sebepler → WorkSession sonlandır (üretim alınmayacaksa)
      if (currentEmployee) {
        try {
          await fetch('http://localhost:7001/api/worksessions/end', {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ employeeId: currentEmployee.id, reason: finalReason, productionCount: null })
          });
        } catch (apiError) {
          console.error('API Error (end session):', apiError);
        }
      }
      // Sadece assignedEmployeeId temizle (isRunning'i değiştirme - PLC'den gelecek!)
      setMachines(prev => prev.map(machine => 
        machine.id === selectedMachineId 
          ? { ...machine, assignedEmployeeId: undefined }
          : machine
      ));
      setActiveSession(null);
      await syncActiveSessions();
      if (stepBeforePopup) {
      setStep(stepBeforePopup);
      setStepBeforePopup(null);
    } else {
      setStep('card-menu');
    }
    }
  };

  // (Molayı Bitir akışı kaldırıldı; mola, kartla dönüşte veya yeni oturumda otomatik kapanır)

  const handleMachineRestartConfirm = () => {
    // MachineEvent zaten otomatik olarak kapatıldı (popup açılırken)
    // Bu fonksiyon sadece popup'ı kapatıyor
    setSuccess(`✅ ${machines.find(m => m.id === selectedMachineId)?.name} duruş süresi kaydedildi!`);
    if (stepBeforePopup) {
    setStep(stepBeforePopup);
    setStepBeforePopup(null);
  } else {
    setStep('card-menu');
  }
  };

  const endSession = () => {
    if (!activeSession) return;
    
    // Sayaç durdurma
    setSessionStartTime(null);
    
    // Üretim miktarı girişi için yönlendir
    setStep('production-input');
  };

  // NOT: Makine başladığında otomatik event kapatma KALDIRILDI
  // Event kapatma sadece handleMachineRestartConfirm'de yapılıyor (popup'tan sonra)

  // Kart okutma → varsa kişisel mola bitir ve aynı makinede devam


  const handleProductionSubmit = async () => {
    if (!productionCount.trim() || isNaN(Number(productionCount))) {
      setError('Lütfen geçerli bir üretim miktarı giriniz.');
      return;
    }
    
    // Kullanıcıdan seçilen sebep ile gönder
    const production = parseInt(productionCount);
    let finalReason = '';
    if (activeSession && selectedMachineId) {
      // Eğer makine durduysa reason 'Makine durdu' olmalı
      const machine = machines.find(m => m.id === selectedMachineId);
      if (machine && !machine.isRunning) {
        finalReason = 'Makine durdu';
      } else {
        finalReason = 'Mesai sonlandırma'; // Veya UI'dan seçilen sebep
      }
    } else {
      finalReason = 'Mesai sonlandırma';
    }
    try {
      if (activeSession && currentEmployee) {
        await fetch('http://localhost:7001/api/worksessions/end', {
          method: 'POST',
          headers: {
            'Content-Type': 'application/json',
          },
          body: JSON.stringify({
            employeeId: currentEmployee.id,
            reason: finalReason,
            productionCount: production
          })
        });
      }
    } catch (apiError) {
      console.error('API Error:', apiError);
    }
    
    setSuccess(`Mesai sonlandırıldı - Üretim: ${production} parça - EndTime: ${new Date().toLocaleTimeString('tr-TR')}`);
    
    // Sadece assignedEmployeeId temizle (isRunning'i değiştirme - PLC'den gelecek!)
    setMachines(prev => prev.map(machine => 
      machine.id === activeSession?.machineId 
        ? { ...machine, assignedEmployeeId: undefined }
        : machine
    ));
    
    // Alanları temizle
    setActiveSession(null);
    setSelectedMachineId(null);
    setCurrentEmployee(null);
    setSessionStartTime(null); // Sayaç durdurma
    setProductionCount('');
    // ...existing code...
    setStep('card-menu');
  };

  // Otomatik veya manuel çıkış (3 sn sonrası ya da iptal)
  const handleAutoLogout = () => {
    setCurrentEmployee(null);
    setSelectedMachineId(null);
    setActiveSession(null);
    setSessionStartTime(null); // Sayaç durdurma
    setStep('card-menu');
    setSuccess('Otomatik çıkış yapıldı.');
    setError(null);
  };

  const getSessionDuration = () => {
    return elapsedTime;
  };


  // Vardiya saatleri (API'den alınacak)
  const [shiftStart, setShiftStart] = useState<number | null>(null);
  const [shiftEnd, setShiftEnd] = useState<number | null>(null);

  // Vardiya saatini API'den çek
  useEffect(() => {
    const fetchShiftStatus = async () => {
      try {
        const res = await fetch('http://localhost:7001/api/dashboard/shift-status');
        if (res.ok) {
          const data = await res.json();
          setShiftStart(Number(data.shiftStart));
          setShiftEnd(Number(data.shiftEnd));
        }
      } catch (err) {
        console.error('Vardiya saati alınamadı:', err);
      }
    };
    fetchShiftStatus();
  }, []);

  return (
    <div className="worker-interface">
      {/* MachineStartWarnings popup'ı her zaman DOM'da, overlay çakışmasın diye z-index düşük tutuldu */}
      <MachineStartWarnings showCloseButton />
      {/* Header */}
      <div className="worker-header">
        <div className="header-content">
          <h1>🏭 Verimlilik Takip Sistemi</h1>
          <div className="header-info" style={{ display: 'flex', alignItems: 'center', gap: 16 }}>
            <span className="plc-status">
              {machines.some(m => m.isConnected) ? '🔌 PLC Bağlı' : '🔌 PLC Bağlı Değil'}
            </span>
            {statusText && (
              <span style={{
                background: 'linear-gradient(135deg, #e3f0fd 0%, #d0e6fa 100%)',
                color: '#1760a5',
                fontWeight: 700,
                fontSize: '1.08rem',
                borderRadius: 24,
                padding: '7px 22px',
                boxShadow: '0 2px 8px #1976d222',
                letterSpacing: 0.1,
                minWidth: 90,
                textAlign: 'center',
                border: 'none',
                marginLeft: 8,
                transition: 'all 0.2s',
                display: 'inline-block',
              }}>{statusText}</span>
            )}
          </div>
        </div>
      </div>

      {/* Mesajlar */}
      {error && (
        <div className="message error">
          <span>{error}</span>
          <button
            onClick={() => setError(null)}
            style={{
              color: '#222',
              background: 'transparent',
              border: 'none',
              fontSize: 20,
              fontWeight: 700,
              marginLeft: 12,
              cursor: 'pointer',
              lineHeight: 1,
              padding: 0,
              transition: 'color 0.2s',
            }}
            onMouseOver={e => (e.currentTarget.style.color = '#111')}
            onMouseOut={e => (e.currentTarget.style.color = '#222')}
            aria-label="Kapat"
          >
            ✕
          </button>
        </div>
      )}
      {success && (
        <div className="message success">
          <span>{success}</span>
          <button
            onClick={() => setSuccess(null)}
            style={{
              color: '#222',
              background: 'transparent',
              border: 'none',
              fontSize: 20,
              fontWeight: 700,
              marginLeft: 12,
              cursor: 'pointer',
              lineHeight: 1,
              padding: 0,
              transition: 'color 0.2s',
            }}
            onMouseOver={e => (e.currentTarget.style.color = '#111')}
            onMouseOut={e => (e.currentTarget.style.color = '#222')}
            aria-label="Kapat"
          >
            ✕
          </button>
        </div>
      )}

      {/* Ana İçerik */}
      <div className="worker-content">
        
        {/* Adım 1: Kart Okutma */}
        {step === 'card-menu' && (
          <div className="card-menu" style={{ display: 'flex', flexDirection: 'column', alignItems: 'center', justifyContent: 'center', minHeight: 400 }}>
            <div
              style={{
                border: '2px solid #bdbdbd',
                background: '#f8f8fa',
                borderRadius: 16,
                boxShadow: '0 2px 8px #bdbdbd22',
                padding: '32px 32px 28px 32px',
                minWidth: 320,
                display: 'flex',
                flexDirection: 'column',
                alignItems: 'center',
                marginBottom: 150,
              }}
            >
              <h2 style={{marginBottom: 24, marginTop: 0, fontWeight: 500, color: '#222', letterSpacing: 1}}>
                <span role="img" aria-label="user" style={{marginRight: 8, fontSize: 15}}>👤</span>
                Sicil Numaranızın son 4 hanesi ve Şifreniz ile Giriş Yapın
              </h2>
              <form
                onSubmit={e => {
                  e.preventDefault();
                  const sicil = (e.target as any).elements.sicil.value.trim();
                  const password = (e.target as any).elements.password.value;
                  if (!sicil) { setError('Lütfen sicil numarası girin'); return; }
                  if (!password) { setError('Lütfen şifre girin'); return; }
                  setError(null);
                  handleCardLogin(sicil, password);
                }}
                style={{ display: 'flex', flexDirection: 'column', alignItems: 'center', gap: 16 }}
              >
                <input
                  name="sicil"
                  type="text"
                  placeholder="Sicil Numarası"
                  style={{ fontSize: 18, padding: '7px 16px', borderRadius: 7, border: '2px solid #bbb', width: 200, textAlign: 'center', letterSpacing: 1, background: '#333', color: '#eee', marginBottom: 0 }}
                  autoFocus
                />
                <input
                  name="password"
                  type="password"
                  placeholder="Şifre"
                  style={{ fontSize: 18, padding: '7px 16px', borderRadius: 7, border: '2px solid #bbb', width: 200, textAlign: 'center', letterSpacing: 1, background: '#333', color: '#eee', marginBottom: 0 }}
                  autoFocus
                />
                <button type="submit" style={{ fontSize: 15, padding: '9px 18px', borderRadius: 8, background: '#4a90e2', color: '#fff', border: 'none', fontWeight: 700, cursor: 'pointer', marginTop: 8 }}>Giriş Yap</button>
              </form>
            </div>
          </div>
        )}
        
        {/* Makine Durum Paneli: Tüm makinelerin anlık durumu */}
        {/* Grafik paneli sadece giriş ekranında gösterilsin */}
        {/* {step === 'card-menu' && (
          <div>
            <AllMachinesStatusPanel />
          </div>
        )} */}

        {/* Adım 1.5: İş Alanı Seçimi */}
        {step === 'work-area-selection' && currentEmployee && (
          <div className="work-area-selection">
            <div className="employee-info-large">
              <h2>👤 {currentEmployee.name}</h2>
              <p>{currentEmployee.department} • Kart: {currentEmployee.cardNumber}</p>
            </div>
            <h3 style={{ textAlign: 'center', color: 'white', fontSize: '2rem', marginBottom: '3rem' }}>
              🎯 Hangi Alanda Çalışacaksınız?
            </h3>
            <div className="work-area-button-grid">
              <button className="work-area-big-button dokuma" onClick={() => handleWorkAreaSelect('dokuma')}>
                <div className="work-area-icon">🏭</div>
                <div className="work-area-name">DOKUMA</div>
                <div className="work-area-desc">Makine ile üretim</div>
              </button>
              {/* <button className="work-area-big-button terzilik" onClick={() => handleWorkAreaSelect('terzilik')}>
                <div className="work-area-icon">✂️</div>
                <div className="work-area-name">TERZİLİK</div>
                <div className="work-area-desc">Kenar kapama işlemleri</div>
              </button>
              <button className="work-area-big-button paketleme" onClick={() => handleWorkAreaSelect('paketleme')}>
                <div className="work-area-icon">📦</div>
                <div className="work-area-name">PAKETLEME</div>
                <div className="work-area-desc">Yastık paketleme</div>
              </button> */}
            </div>
          </div>
        )}


        {/* Dokuma adımlarının hepsinde tek bir MachineGroupStepper ile yönetim */}
        {(step === 'dokuma-main-group' || step === 'dokuma-sub-group' || step === 'dokuma-machine-group' || step === 'machine-selection') && (
          <div className="work-area-selection">
            <div className="employee-info-large">
              <h2>👤 {currentEmployee?.name}</h2>
              <p>{currentEmployee?.department} • Kart: {currentEmployee?.cardNumber}</p>
            </div>
            <h3 style={{ textAlign: 'center', color: 'white', fontSize: '2rem', marginBottom: '3rem' }}>
              🏭 Dokuma Alanı Seçin
            </h3>
            <MachineGroupStepper
              onMachineSelect={machine => {
                setSelectedMachineId(machine.id);
                startSession(machine.id);
                setStep('session-active');
              }}
              onStatusTextChange={setStatusText}
              shiftStart={shiftStart}
              shiftEnd={shiftEnd}
              onBack={() => setStep('work-area-selection')}
            />
          </div>
        )}

        {/* Adım 2.5: Üretim Emri Seçimi */}
        {step === 'order-selection' && currentEmployee && selectedMachineId && (
          <div className="order-selection">
            <div className="employee-info-large">
              <h2>👤 {currentEmployee.name}</h2>
              <p>Makine: {machines.find(m => m.id === selectedMachineId)?.name}</p>
            </div>
            
            <h3 style={{ textAlign: 'center', color: 'white', fontSize: '1.8rem', marginBottom: '2rem' }}>
              📋 Hangi Emir İçin Çalışacaksınız?
            </h3>
            
            {loading && <p style={{ textAlign: 'center', color: 'white' }}>Emirler yükleniyor...</p>}
            
            <div className="order-button-grid">
              {availableOrders.map(order => (
                <button 
                  key={order.id}
                  className="order-big-button"
                  onClick={() => handleOrderSelect(order.id)}
                >
                  <div className="order-btn-code">{order.orderCode}</div>
                  <div className="order-btn-product">{order.productName}</div>
                  <div className="order-btn-progress">
                    <div className="progress-info">
                      {order.actualQuantity} / {order.targetQuantity} adet
                    </div>
                    <div className="progress-bar-small">
                      <div 
                        className="progress-fill-small" 
                        style={{ width: `${Math.min(order.progress, 100)}%` }}
                      ></div>
                    </div>
                    <div className="progress-percent">{order.progress.toFixed(1)}%</div>
                  </div>
                  <div className="order-btn-status">
                    {order.status === 'InProgress' ? '⚙️ Devam Ediyor' : '📅 Planlı'}
                  </div>
                </button>
              ))}
              
              {/* Emirsiz çalışma opsiyonu */}
              <button 
                className="order-big-button no-order"
                onClick={() => handleOrderSelect(null)}
              >
                <div className="order-btn-icon">🔧</div>
                <div className="order-btn-code">Emirsiz Çalışma</div>
                <div className="order-btn-product">Bakım / Test / Diğer</div>
              </button>
            </div>
          </div>
        )}

        {/* Terzilik İstasyonu Seçimi */}
        {step === 'tailoring-selection' && currentEmployee && (
          <div className="tailoring-selection">
            <div className="employee-info-large">
              <h2>👤 {currentEmployee.name}</h2>
              <p>{currentEmployee.department}</p>
            </div>
            
            <h3 style={{ textAlign: 'center', color: 'white', fontSize: '1.8rem', marginBottom: '2rem' }}>
              ✂️ Hangi Terzilik İstasyonunda Çalışacaksınız?
            </h3>
            
            <div className="station-button-grid">
              {tailoringStations.map(station => (
                <button 
                  key={station.id}
                  className="station-big-button"
                  onClick={() => handleTailoringSelect(station.id)}
                >
                  <div className="station-btn-icon">✂️</div>
                  <div className="station-btn-name">{station.name}</div>
                  <div className="station-btn-info">
                    Ürün: {station.productName || 'Tümü'}
                  </div>
                  <div className="station-btn-stats">
                    👥 {station.currentEmployees || 0}/{station.plannedEmployeeCount}
                  </div>
                </button>
              ))}
            </div>
          </div>
        )}

        {/* Paketleme İstasyonu Seçimi */}
        {step === 'packaging-selection' && currentEmployee && (
          <div className="tailoring-selection">
            <div className="employee-info-large">
              <h2>👤 {currentEmployee.name}</h2>
              <p>{currentEmployee.department}</p>
            </div>
            
            <h3 style={{ textAlign: 'center', color: 'white', fontSize: '1.8rem', marginBottom: '2rem' }}>
              📦 Paketleme İstasyonu Seçin
            </h3>
            
            {loading && <p style={{ textAlign: 'center', color: 'white' }}>İstasyonlar yükleniyor...</p>}
            
            {packagingStations.length === 0 && !loading && (
              <p style={{ textAlign: 'center', color: '#ffeb3b', fontSize: '1.2rem' }}>
                Aktif paketleme istasyonu bulunmuyor.
              </p>
            )}
            
            <div className="order-button-grid">
              {packagingStations.map(station => {
                const progressPercent = station.plannedQuantity > 0 
                  ? ((station.currentQuantity || 0) / station.plannedQuantity) * 100 
                  : 0;
                
                return (
                  <button 
                    key={station.id}
                    className="order-big-button"
                    onClick={() => handlePackagingSelect(station.id)}
                  >
                    <div className="order-btn-code">{station.name}</div>
                    <div className="order-btn-product">
                      {station.productName} {station.availablePackagingTypes ? `- ${station.availablePackagingTypes}` : ''}
                    </div>
                    <div className="order-btn-progress">
                      <div className="progress-info">
                        {station.currentQuantity || 0} / {station.plannedQuantity} adet
                      </div>
                      <div className="progress-bar-small">
                        <div 
                          className="progress-fill-small" 
                          style={{ width: `${Math.min(progressPercent, 100)}%` }}
                        ></div>
                      </div>
                      <div className="progress-percent">{progressPercent.toFixed(1)}%</div>
                    </div>
                    <div className="order-btn-status">
                      {station.status === 'InProgress' ? '⚙️ Devam Ediyor' : '📅 Planlı'}
                    </div>
                  </button>
                );
              })}
            </div>
          </div>
        )}

        {/* Adım 3: Aktif Mesai */}
        {step === 'session-active' && activeSession && currentEmployee && (
          <>
            {(() => {
              return null;
            })()}
            <div className="session-active">
            <div className="session-header">
              <h2>⚙️ Aktif Mesai</h2>
              <div className="session-info">
                <div className="info-item">
                  <span className="label">Çalışan:</span>
                  <span className="value">{currentEmployee.name}</span>
                </div>
                <div className="info-item">
                  <span className="label">Makine:</span>
                  <span className="value">{machines.find(m => m.id === activeSession.machineId)?.name}</span>
                </div>
                <div className="info-item">
                  <span className="label">Süre:</span>
                  <span className="value duration">{getSessionDuration()}</span>
                </div>
              </div>
            </div>

            <div className="session-controls">
              <button 
                className="btn btn-info"
                onClick={() => { setStopMode('employee'); setSelectedMachineId(activeSession.machineId); setStep('stop-session'); }}
              >
                ⏸️ Mesaiyi Dondur
              </button>
              <button 
                className="btn btn-danger"
                onClick={endSession}
              >
                🛑 Mesai Sonlandır
              </button>
            </div>

            {/* Makine Durumu */}
            <div className="machine-status">
              <div className="status-card">
                <h4>Makine Durumu</h4>
                <div className="status-info">
                  <span className={`status-indicator ${machines.find(m => m.id === activeSession.machineId)?.isRunning ? 'running' : 'stopped'}`}>
                    {machines.find(m => m.id === activeSession.machineId)?.isRunning ? '🟢 Çalışıyor' : '🔴 Durdu'}
                  </span>
                </div>
              </div>
            </div>
            </div>
          </>
        )}

        {/* Adım 4: Mesaiyi Durdur Seçeneği */}
        {step === 'stop-session' && currentEmployee && (
          <div className="stop-session-card">
            <h3>🛑 Mesaiyi Durdur</h3>
            <p>Hoş geldiniz, {currentEmployee.name}!</p>
            <p><strong>Makine:</strong> {machines.find(m => m.id === selectedMachineId)?.name}</p>
            <p>Aktif mesainizi durdurmak için sebep seçin:</p>
            
            <div className="reason-buttons">
              <button className="reason-btn" onClick={() => handleStopReason('Kişisel Mola')}>👤 Kişisel Mola</button>
              <button className="reason-btn" onClick={() => handleStopReason('İhtiyaç Molası')}>🚻 İhtiyaç Molası</button>
            </div>
            
            {/* Mola seçilince zaten otomatik giriş ekranına dönülecek; iptal butonu kaldırıldı */}
          </div>
        )}

        {/* Adım 5: Makine Durdurma Sebepleri - ÇOKLU POPUP */}
        <div
          style={{
            display: filteredOpenMachineEvents.length > 0 ? 'flex' : 'none',
            position: 'fixed',
            top: 0,
            left: 0,
            width: '100vw',
            height: '100vh',
            backgroundColor: 'rgba(0,0,0,0.85)',
            zIndex: 10001,
            justifyContent: 'center',
            alignItems: 'center',
          }}
        >
          <div style={{
            display: 'flex',
            flexWrap: 'wrap',
            gap: '32px',
            justifyContent: 'center',
            alignItems: 'center',
            maxWidth: '90vw',
            width: 'auto',
          }}>
            {filteredOpenMachineEvents.map((pending) => (
              <div key={pending.eventId} className="stop-reasons mandatory-popup" style={{
                backgroundColor: '#fff',
                padding: '40px',
                borderRadius: '15px',
                maxWidth: '500px',
                minWidth: '340px',
                width: '100%',
                boxShadow: '0 0 50px rgba(255, 0, 0, 0.5)',
                border: '3px solid #ff6b6b',
                margin: 0,
                display: 'flex',
                flexDirection: 'column',
                alignItems: 'center',
              }}>
                <h2 style={{ fontSize: '32px', marginBottom: '20px', color: '#ff6b6b' }}>
                  ⚠️ ZORUNLU: Duruş Sebebi Seçin! (Event #{pending.eventId})
                </h2>
                {/* Makine çalışıyorsa KIRMIZI UYARI */}
                {machines.find(m => m.id === pending.machineId)?.isRunning && (
                  <div
                    style={{
                      backgroundColor: '#ff6b6b',
                      color: 'white',
                      padding: '15px',
                      borderRadius: '8px',
                      marginBottom: '20px',
                      fontWeight: 'bold',
                      fontSize: '18px',
                      animation: 'pulse 1s infinite'
                    }}
                  >
                    🚨 MAKİNE HALA ÇALIŞIYOR! 🚨<br/>
                    Lütfen duruş sebebini seçin!
                  </div>
                )}
                <p style={{ fontSize: '20px', marginBottom: '10px' }}>
                  Makine: <strong>{machines.find(m => m.id === pending.machineId)?.name}</strong>
                </p>
                <p style={{ color: '#666', marginBottom: '30px' }}>
                  Sistem kilitli - Duruş sebebi seçmeden devam edemezsiniz!
                </p>
                <div className="reason-buttons" style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '15px' }}>
                  {(() => {
                    // Aynı kodu burada tekrar tanımlıyoruz ki reasons dizisi her popup için dinamik olsun
                    const machine = machines.find(m => m.id === pending.machineId);
                    let groupName = '';
                    if (machine && (machine).groupName) {
                      groupName = (machine).groupName;
                    } else if (machine && machine.name && machine.name.toLowerCase().includes('nsc')) {
                      groupName = 'NSC';
                    }
                    const nscReasons = [
                      { label: '🔧 Makine Arızası', value: 'Makine Arızası' },
                      { label: '🧵 İplik Değişimi', value: 'İplik Değişimi' },
                      { label: '📋 Üretim Planı Değişikliği', value: 'Üretim Planı Değişikliği' },
                      { label: '☕ Operatör Molası', value: 'Operatör Molası' },
                      { label: '🔄 Ürün Değişimi', value: 'Ürün Değişimi' },
                      { label: '🛑 Tıkanma', value: 'Tıkanma' },
                      { label: '🧶 Elyaf Sarma', value: 'Elyaf Sarma' }
                    ];
                    const stdReasons = [
                      { label: '🔧 Makine Arızası', value: 'Makine Arızası' },
                      { label: '🧵 İplik Değişimi', value: 'İplik Değişimi' },
                      { label: '📋 Üretim Planı Değişikliği', value: 'Üretim Planı Değişikliği' },
                      { label: '☕ Operatör Molası', value: 'Operatör Molası' }
                    ];
                    const isNSC = /^nsc/i.test(groupName.trim());
                    const reasons = isNSC ? nscReasons : stdReasons;
                    return reasons.map(r => (
                      <button
                        key={r.value}
                        className="reason-btn"
                        tabIndex={0}
                        onClick={() => handleStopReason(r.value, pending)}
                        onKeyDown={e => { if (e.key === 'Enter' || e.key === ' ') { handleStopReason(r.value, pending); }}}
                        style={{ fontSize: '18px', padding: '20px', pointerEvents: 'auto' }}
                      >
                        {r.label}
                      </button>
                    ));
                  })()}
                </div>
                <p style={{ marginTop: '20px', fontSize: '14px', color: '#999', textAlign: 'center' }}>
                  ⚠️ Bu popup sayfa yenilense bile kapanmaz
                </p>
              </div>
            ))}
          </div>
        </div>

        {/* Adım 6: Üretim Miktarı Girişi */}
        {step === 'production-input' && (
          <div className="production-input-card">
            <h2>📊 Üretim Miktarı</h2>
            <p>Hoş geldiniz, {currentEmployee?.name}!</p>
            <p><strong>Makine:</strong> {machines.find(m => m.id === activeSession?.machineId)?.name}</p>
            <p>Bu mesai süresinde kaç parça ürettiniz?</p>
            
            <div className="production-input">
              <input
                type="number"
                value={productionCount}
                onChange={(e) => setProductionCount(e.target.value)}
                placeholder="Üretim miktarını giriniz"
                className="production-textbox"
                min="0"
                step="1"
                autoFocus
              />
              <div className="input-info">
                <small>💡 Admin tarafından belirlenen hedef: 100 parça/saat</small>
              </div>
            </div>
            
            <div className="production-actions">
              <button 
                className="btn btn-primary"
                onClick={handleProductionSubmit}
                disabled={!productionCount.trim() || isNaN(Number(productionCount))}
              >
                ✅ Mesaiyi Bitir
              </button>
              <button 
                className="btn btn-secondary"
                onClick={() => setStep('session-active')}
              >
                ↩️ Geri Dön
              </button>
            </div>
          </div>
        )}
      </div>
    </div>
  );
};

export default WorkerInterface;