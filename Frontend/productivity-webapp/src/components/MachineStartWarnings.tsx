import React, { useEffect, useState, useRef } from "react";
import { apiUrl } from "../config/apiBase";

interface Warning {
  machineName: string;
  machineId?: number | string;
  durationMinutes?: number; // yedek, eski API için
  makineBaslatilmadiHours?: number; // backend'den gelen makine başlatılamadı süresi (saat)
  employee?: string; // backend'den gelen çalışan adı
}


const POPUP_DURATION_MS = 3 * 60 * 1000; // 3 dakika
const POPUP_CHECK_INTERVAL_MS = 10 * 60 * 1000; // 10 dakika

interface MachineStartWarningsProps {
  showCloseButton?: boolean;
}

const MachineStartWarnings: React.FC<MachineStartWarningsProps> = ({ showCloseButton }) => {
  const [warnings, setWarnings] = useState<Warning[]>([]);
  const [showPopup, setShowPopup] = useState(false);
  const [manualCloseCooldown, setManualCloseCooldown] = useState(false);
  const manualCloseTimeoutRef = useRef<number | null>(null);
  const popupTimeoutRef = useRef<number | null>(null);
  const checkIntervalRef = useRef<number | null>(null);
  const [latestWarnings, setLatestWarnings] = useState<Warning[]>([]);

  // Uyarıları çek
  const fetchWarnings = async () => {
    try {
      const res = await fetch(apiUrl("/api/machinestartwarnings"));
      if (res.ok) {
        const data = await res.json();
        setWarnings(data);
      }
    } catch {
      // Backend kapalıysa sessizce geç (dev proxy / API restart)
    }
  };

  // Her 10 sn'de bir uyarı güncelle (arka planda)
  useEffect(() => {
    fetchWarnings();
    const interval = setInterval(fetchWarnings, 10000);
    return () => clearInterval(interval);
  }, []);

  // Her 10 dakikada bir popup kontrolü (manuel kapatma varsa 5 dk bekle)
  useEffect(() => {
    const checkAndShowPopup = () => {
      if (manualCloseCooldown) return;
      const hasLongWarning = latestWarnings.some(w => w.durationMinutes >= 5);
      if (hasLongWarning) {
        setShowPopup(true);
        if (popupTimeoutRef.current) clearTimeout(popupTimeoutRef.current);
        popupTimeoutRef.current = window.setTimeout(() => setShowPopup(false), POPUP_DURATION_MS);
      }
    };
    checkAndShowPopup();
    if (checkIntervalRef.current) clearInterval(checkIntervalRef.current);
    checkIntervalRef.current = window.setInterval(() => {
      checkAndShowPopup();
    }, POPUP_CHECK_INTERVAL_MS);
    return () => {
      if (checkIntervalRef.current) clearInterval(checkIntervalRef.current);
      if (popupTimeoutRef.current) clearTimeout(popupTimeoutRef.current);
      if (manualCloseTimeoutRef.current) clearTimeout(manualCloseTimeoutRef.current);
    };
  }, [latestWarnings, manualCloseCooldown]);

  // Uyarılar güncellendikçe en günceli sakla
  useEffect(() => {
    setLatestWarnings(warnings);
    // Uyarı tamamen kaybolursa manuel cooldown sıfırlansın
    if (warnings.length === 0 && manualCloseCooldown) {
      setManualCloseCooldown(false);
      if (manualCloseTimeoutRef.current) clearTimeout(manualCloseTimeoutRef.current);
    }
  }, [warnings, manualCloseCooldown]);

  // Manuel kapatma butonu
  const handleManualClose = () => {
    setShowPopup(false);
    setManualCloseCooldown(true);
    if (manualCloseTimeoutRef.current) clearTimeout(manualCloseTimeoutRef.current);
    manualCloseTimeoutRef.current = window.setTimeout(() => setManualCloseCooldown(false), 5 * 60 * 1000);
  };


  // Atanmış makineyi al
  const assignedMachineId = localStorage.getItem('assignedMachineId');
  

  // Sadece atanmış makineye ait uyarıları filtrele
  const filteredWarnings = React.useMemo(() => {
    
    if (!assignedMachineId) return [];
    console.log('assignedMachineId', assignedMachineId);
    return warnings.filter(w =>
      String(w.machineId ?? w.machineName) === String(assignedMachineId)
    );
  }, [warnings, assignedMachineId]);
  
  // DEBUG: Uyarı listesini ve assignedMachineId'yi konsola yaz
  useEffect(() => {
  }, [assignedMachineId, warnings, filteredWarnings]);

    if (!showPopup || filteredWarnings.length === 0) return null;

    // Süreyi saat:dakika olarak gösteren yardımcı fonksiyon
    const formatDuration = (minutes: number) => {
      const h = Math.floor(minutes / 60);
      const m = Math.floor(minutes % 60);
      return `${h > 0 ? h + ' saat ' : ''}${m} dakika`;
    };

  return (
    <div style={{
      position: "fixed",
      top: 0,
      left: 0,
      width: "100vw",
      height: "100vh",
      background: "rgba(0,0,0,0.45)",
      zIndex: 9999,
      display: "flex",
      alignItems: "center",
      justifyContent: "center"
    }}>
      <div style={{
        background: "white",
        color: "#b00",
        padding: "44px 60px",
        fontWeight: "bold",
        textAlign: "center",
        fontSize: "2.6rem",
        border: "8px solid #b00",
        borderRadius: "32px",
        boxShadow: "0 0 80px 20px #b003",
        maxWidth: 900,
        minWidth: 480,
        animation: "warning-blink 1s infinite alternate"
      }}>
        <style>{`
          @keyframes warning-blink {
            0% { box-shadow: 0 0 40px 10px #b003, 0 0 0 0 #b00; border-color: #b00; }
            100% { box-shadow: 0 0 120px 40px #ff000055, 0 0 0 16px #ff000055; border-color: #ff0000; }
          }
        `}</style>
        {showCloseButton && (
          <button
            onClick={handleManualClose}
            style={{
              position: 'absolute', right: 32, top: 32, zIndex: 10000, background: '#fff', color: '#b00', border: '2px solid #b00', borderRadius: 8, fontSize: 24, fontWeight: 700, padding: '8px 20px', cursor: 'pointer', boxShadow: '0 2px 8px #b003', transition: 'background 0.2s',
            }}
            aria-label="Uyarı popup'ını kapat"
          >
            ✕
          </button>
        )}
        {filteredWarnings.map((w, i) => (
          <div key={i} style={{ marginBottom: 48 }}>
            <div style={{ fontWeight: 900, fontSize: "3.2rem", letterSpacing: 1, marginBottom: 12, color: "#b00", textShadow: "0 2px 8px #fff, 0 0 2px #b003" }}>
              {w.machineName.toUpperCase()} MAKİNESİ
            </div>
            <div style={{ fontSize: "2.1rem", fontWeight: 800, marginBottom: 10, color: "black" }}>
              {formatDuration(
                w.makineBaslatilmadiHours !== undefined
                  ? Math.round((w.makineBaslatilmadiHours * 60) + 2)
                  : (w.durationMinutes ?? 0)
              )}'dır başlatılmadı!
            </div>
            {w.employee && (
              <div style={{ fontSize: "1.7rem", color: "#b00", fontWeight: 700, marginTop: 18, letterSpacing: 1 }}>
                <span style={{fontSize: "1.2rem", color: "#a00", fontWeight: 600}}>Bağlı çalışan:</span><br/>
                {w.employee.toUpperCase()}
              </div>
            )}
          </div>
        ))}
      </div>
    </div>
  );
};

export default MachineStartWarnings;