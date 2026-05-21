// Dakikayı 'X sa Y dk' formatına çeviren yardımcı fonksiyon
function formatMinutesToHourMinute(min: number) {
  const h = Math.floor(min / 60);
  const m = min % 60;
  return h ? `${h} sa ${m} dk` : `${m} dk`;
}
import React, { useEffect, useState } from "react";
import { CircularProgressbar, buildStyles } from 'react-circular-progressbar';
import 'react-circular-progressbar/dist/styles.css';
import axios from "axios";

interface MachineStatus {
  machineId: number;
  name: string;
  isRunning: boolean;
  lastStateChange: string;
  runningDurationMinutes: number;
  stoppedDurationMinutes: number;
  efficiency: number;
  lastFault?: {
    reason: string;
    startTime: string;
    durationMinutes: number;
  } | null;
  activeEmployeeName?: string;
  isStarted?: boolean; // Makine başlatıldı mı (opsiyonel, API'den gelirse)
  notStartedDuration?: number; // Başlatılmadıysa geçen süre (dk)
  hasNoSignalWhileRunning?: boolean; // Sinyal yokken çalışıyor mu?
}

const MachineStatusGauge: React.FC<{ machineId: number }> = ({ machineId }) => {
  const [data, setData] = useState<MachineStatus | null>(null);
  const [notStartedInfo, setNotStartedInfo] = useState<{duration: number}|null>(null);
  const [blink, setBlink] = useState(false);

  useEffect(() => {
    let isMounted = true;
    const fetchStatus = () => {
      axios.get(`/api/reports/machine-status/${machineId}`)
        .then(async (res) => {
          const machineData = res.data;
          // Aktif çalışanı çek
          let activeEmployeeName = undefined;
          try {
            const wsRes = await axios.get(`/api/worksessions/active-for-machine?machineId=${machineId}`);
            if (wsRes.data && wsRes.data.employeeName) {
              activeEmployeeName = wsRes.data.employeeName;
            }
          } catch {}
          if (isMounted) {
            setData({ ...machineData, activeEmployeeName });
            setNotStartedInfo(machineData.notStartedDuration ? {duration: machineData.notStartedDuration} : null);
          }
        })
        .catch((err) => {
          if (isMounted) {
            console.error('Makine API hatası:', err);
          }
        });
    };
    fetchStatus();
    const interval = setInterval(fetchStatus, 10000); // 10 saniyede bir güncelle
    return () => { isMounted = false; clearInterval(interval); };
  }, [machineId]);
  // Yanıp sönme için interval
  useEffect(() => {
    if (data && typeof data.notStartedDuration === 'number' && data.notStartedDuration > 0) {
      const interval = setInterval(() => setBlink(b => !b), 700);
      return () => clearInterval(interval);
    } else {
      setBlink(false);
    }
  }, [data?.notStartedDuration]);

  if (!data) return <div>Yükleniyor...</div>;

  // Gauge için değerler
  const efficiencyValue = data.efficiency || 0;

  // Kartın border ve arka planı her zaman sabit
  const cardStyle: React.CSSProperties = {
    maxWidth: 400,
    margin: "0 auto",
    borderRadius: 18,
    padding: 24,
    minHeight: 380,
    position: 'relative' as 'relative',
    background: data.isRunning ? '#e8f5e9' : '#ffebee',
    border: data.isRunning ? '3px solid #0caf14' : '3px solid #d32f2f',
    boxShadow: data.isRunning ? '0 2px 12px #43a04722' : '0 2px 12px #d32f2f22',
    transition: 'background 0.3s, border 0.3s, box-shadow 0.3s',
  };

  return (
    <div style={cardStyle}>
      <style>{`
        @keyframes pulse-warning {
          0% { box-shadow: 0 0 24px 4px #ffb30055, 0 0 0 0 #ffb30022; }
          100% { box-shadow: 0 0 48px 12px #ffb30099, 0 0 0 12px #ffb30022; }
        }
      `}</style>
      <h3 style={{textAlign:'center', letterSpacing:1, fontWeight:700, color:'#222', marginBottom:12}}>{data.name}</h3>
      <div style={{ width: 120, height: 120, margin: '0 auto' }}>
        <CircularProgressbar
          value={efficiencyValue}
          text={`${efficiencyValue}%`}
          styles={buildStyles({
            pathColor: efficiencyValue < 20 ? '#EA4228' : efficiencyValue < 50 ? '#af19f5' : efficiencyValue < 80 ? '#5BE12C' : '#0035c8',
            textColor: '#222',
            trailColor: 'white',
          })}  
        />
      </div>
      <div
        style={{
          marginTop: 22,
          fontSize: 16,
          color: '#222',
          textAlign: 'center',
          fontWeight: 350,
          border: '2px solid #bdbdbd',
          background: '#f8f8fa',
          borderRadius: 14,
          padding: '18px 10px 12px 10px',
          boxShadow: '0 2px 8px #bdbdbd22',
          maxWidth: 340,
          marginLeft: 'auto',
          marginRight: 'auto',
          minHeight: 120,
        }}
      >
        <b>Aktif Çalışan:</b> {data.activeEmployeeName && data.activeEmployeeName !== 'Yok' ? data.activeEmployeeName : <span style={{color:'#888'}}>Yok</span>}
        <br />
        <b>Durum:</b>{' '}
        <span style={{ fontWeight: 600,
              fontSize: 20, color: data.isRunning ? 'green' : 'red' }}>
          {data.isRunning ? 'Çalışıyor' : 'Duruşta'}
        </span>
        <br />
        <b>
          {data.isRunning ? 'Çalışma Süresi:' : 'Duruş Süresi:'}
        </b>{' '}
        {(() => {
          const running = Math.round(data.runningDurationMinutes || 0);
          const stopped = Math.round(data.stoppedDurationMinutes || 0);
          const total = running + stopped;
          if (data.isRunning) {
            const percent = total > 0 ? ((running / total) * 100).toFixed(1) : '0';
            return `${formatMinutesToHourMinute(running)} (%${percent})`;
          } else {
            const percent = total > 0 ? ((stopped / total) * 100).toFixed(1) : '0';
            return `${formatMinutesToHourMinute(stopped)} (%${percent})`;
          }
        })()}
        <br />
        {/* Başlatılmadı uyarısı */}
        {typeof data.notStartedDuration === 'number' && data.notStartedDuration > 0 && (
          <div
            className={blink ? 'machine-warning-blink' : 'machine-warning'}
            style={{
              margin: '14px 0 0 0',
              color: '#f13514',
              fontWeight: 600,
              fontSize: 20,
              letterSpacing: 1,
              textShadow: '0 2px 8px #fff, 0 0 2px #ffb30033',
              borderRadius: 10,
              background: blink ? '#fffbe6' : '#fff',
              boxShadow: blink ? '0 0 24px 4px #ffb30055' : undefined,
              padding: '6px 0'
            }}
          >
            Hala başlatılmadı: {formatMinutesToHourMinute(Math.round(data.notStartedDuration))}
          </div>
        )}
        {/* Sinyal yokken çalışıyor uyarısı */}
        {data.hasNoSignalWhileRunning && data.notStartedDuration && (
          <div style={{
            margin: '8px 0 0 0',
            color: '#d32f2f',
            fontWeight: 700,
            fontSize: 18,
            letterSpacing: 1,
            textShadow: '0 2px 8px #fff, 0 0 2px #d32f2f33',
            animation: blink ? 'pulse-warning 0.7s alternate' : undefined,
            borderRadius: 10,
            background: blink ? '#ffeaea' : '#fff',
            boxShadow: blink ? '0 0 24px 4px #d32f2f55' : undefined,
            padding: '4px 0'
          }}>
            Makine başlatılmadı: {formatMinutesToHourMinute(Math.round(data.notStartedDuration))}
          </div>
        )}
        {!data.isRunning && data.lastFault && (
          <>
            <b>Duruş Sebebi:</b> {data.lastFault.reason} <br />
            <b>Başlangıç:</b> {new Date(data.lastFault.startTime).toLocaleString()} <br />
          </>
        )}
      </div>
    </div>
  );
};

export default MachineStatusGauge;
