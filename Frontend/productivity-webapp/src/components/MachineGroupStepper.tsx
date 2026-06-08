// API'den makine grubu ağacını çeken ve adım adım seçim ekranı sunan örnek React hook ve component
import MachineStatusGauge from './MachineStatusGauge';
import { useEffect, useState } from 'react';

export function useMachineGroupTree() {
  const [tree, setTree] = useState([]);  
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState(null);
  

  useEffect(() => {
    fetch('/api/machinegroups/tree')
      .then(res => res.json())
      .then(data => {
        setTree(data);
        setLoading(false);
      })
      .catch(e => {
        setError(e);
        setLoading(false);
      });
  }, []);

  return { tree, loading, error };
}

// Adım adım seçim componenti (örnek, özelleştirilebilir)

export function MachineGroupStepper({ onMachineSelect, shiftStart = null, shiftEnd = null, onStatusTextChange, onBack }) {
  const { tree, loading, error } = useMachineGroupTree();
  const [selectedGroup, setSelectedGroup] = useState(null);
  const [selectedSubGroup, setSelectedSubGroup] = useState(null);

  // Yardımcı: Bir grubun altındaki tüm makineleri (alt gruplar dahil) döndür
  function getAllMachinesRecursive(group) {
    let machines = Array.isArray(group.machines) ? group.machines.slice() : [];
    if (Array.isArray(group.children)) {
      group.children.forEach(child => {
        machines = machines.concat(getAllMachinesRecursive(child));
      });
    }
    return machines;
  }

  // Sayaç metni
  let statusText = '';
  let showStatus = false;
  if (!selectedGroup) {
    const allMachines = tree.flatMap(g => getAllMachinesRecursive(g));
    const running = allMachines.filter(m => m.isRunning ?? m.isrunning ?? m.IsRunning).length;
    if (allMachines.length > 0) {
      statusText = `${running}/${allMachines.length} Makine Aktif Çalışıyor`;
      showStatus = true;
    }
  } else if (selectedGroup && !selectedSubGroup) {
    const groupMachines = getAllMachinesRecursive(selectedGroup);
    const running = groupMachines.filter(m => m.isRunning ?? m.isrunning ?? m.IsRunning).length;
    if (groupMachines.length > 0) {
      statusText = `${running}/${groupMachines.length} Makine Aktif Çalışıyor`;
      showStatus = true;
    }
  } else if (selectedSubGroup) {
    const subMachines = getAllMachinesRecursive(selectedSubGroup);
    const running = subMachines.filter(m => m.isRunning ?? m.isrunning ?? m.IsRunning).length;
    if (subMachines.length > 0) {
      statusText = `${running}/${subMachines.length} Makine Aktif Çalışıyor`;
      showStatus = true;
    }
  }

  useEffect(() => {
    if (typeof onStatusTextChange === 'function') {
      onStatusTextChange(showStatus ? statusText : '');
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [statusText, showStatus]);

  if (loading) return <div>Yükleniyor...</div>;
  if (error) return <div>Hata: {error.message}</div>;
 

  // 1. adım: Ana grup seçimi
  if (!selectedGroup) {
    return (
      <>
        <div className="work-area-button-grid">
          {tree.map(group => (
            <button
              key={group.id}
              className="work-area-big-button dokuma"
              onClick={() => setSelectedGroup(group)}
            >
              <div className="work-area-name">{group.name}</div>
            </button>
          ))}
        </div>
        <div style={{ display: 'flex', gap: '1.5rem', marginTop: '2.5rem', justifyContent: 'center' }}>
          <button
            className="back-button stepper-nav-btn"
            style={{
              background: 'linear-gradient(135deg, #b71c1c 0%, #d32f2f 100%)',
              color: 'white',
              fontSize: '1.08rem',
              padding: '10px 22px',
              borderRadius: '10px',
              border: 'none',
              fontWeight: 700,
              boxShadow: '0 2px 8px #0002',
              cursor: 'pointer',
              minWidth: 90
            }}
            onClick={() => {
              onBack && onBack();
            }}
          >
            ← Geri
          </button>
          <button
            className="next-button stepper-nav-btn"
            style={{
              background: 'linear-gradient(135deg, #9e9e9e 0%, #bdbdbd 100%)',
              color: 'white',
              fontSize: '1.08rem',
              padding: '10px 22px',
              borderRadius: '10px',
              border: 'none',
              fontWeight: 700,
              boxShadow: '0 2px 8px #0002',
              cursor: 'not-allowed',
              minWidth: 90,
              opacity: 0.8
            }}
            disabled
            title="Seçim yapmak için karta tıklayın"
          >
            İleri →
          </button>
        </div>
      </>
    );
  }

  // 2. adım: Alt grup seçimi (varsa)
  if (selectedGroup.children && selectedGroup.children.length > 0 && !selectedSubGroup) {
    return (
      <>
        <div className="work-area-button-grid">
          {selectedGroup.children.map(sub => (
            <button
              key={sub.id}
              className="work-area-big-button dokuma"
              onClick={() => setSelectedSubGroup(sub)}
            >
              <div className="work-area-name">{sub.name}</div>
            </button>
          ))}
        </div>
        <div style={{ display: 'flex', gap: '1.5rem', marginTop: '2.5rem', justifyContent: 'center' }}>
          <button
            className="back-button stepper-nav-btn"
            style={{
              background: 'linear-gradient(135deg, #b71c1c 0%, #d32f2f 100%)',
              color: 'white',
              fontSize: '1.08rem',
              padding: '10px 22px',
              borderRadius: '10px',
              border: 'none',
              fontWeight: 700,
              boxShadow: '0 2px 8px #0002',
              cursor: 'pointer',
              minWidth: 90
            }}
            onClick={() => {
              setSelectedGroup(null);
            }}
          >
            ← Geri
          </button>
          <button
            className="next-button stepper-nav-btn"
            style={{
              background: 'linear-gradient(135deg, #9e9e9e 0%, #bdbdbd 100%)',
              color: 'white',
              fontSize: '1.08rem',
              padding: '10px 22px',
              borderRadius: '10px',
              border: 'none',
              fontWeight: 700,
              boxShadow: '0 2px 8px #0002',
              cursor: 'not-allowed',
              minWidth: 90
            }}
            disabled
            title="Seçim yapmak için karta tıklayın"
          >
            İleri →
          </button>
        </div>
      </>
    );
  }

  // 3. adım: Makine seçimi
  const machines = selectedSubGroup ? selectedSubGroup.machines : selectedGroup.machines;
  // Grup adı (alt grup varsa alt grup, yoksa ana grup)
  const currentGroupName = selectedSubGroup?.name || selectedGroup?.name || '';
  if (machines && machines.length > 0) {
    return (
      <>
        <h2 style={{ textAlign: 'center', color: 'white', fontSize: '2rem', marginBottom: '2rem' }}>
          <span role="img" aria-label="factory">🏭</span> Hangi Makinede Çalışacaksınız?
        </h2>
        <div
          className="machine-button-grid"
          style={{
            display: 'grid',
            gridTemplateColumns: 'repeat(auto-fit, minmax(320px, 1fr))',
            gap: '1.5rem',
            justifyItems: 'center',
            alignItems: 'stretch',
            width: '100%',
            margin: '0 auto',
            padding: 0,
            maxWidth: 1200,
          }}
        >
          {machines.map(machine => {
            const now = new Date();
            let isInShift = false;
            if (typeof shiftStart === 'number' && typeof shiftEnd === 'number') {
              const hour = now.getHours();
              if (shiftStart < shiftEnd) {
                isInShift = hour >= shiftStart && hour < shiftEnd;
              } else {
                isInShift = hour >= shiftStart || hour < shiftEnd;
              }
            } else {
              isInShift = true; // Vardiya yoksa hep true
            }
            const today = new Date();
            const start = new Date(machine.scheduleStartDate);
            const end = new Date(machine.scheduleEndDate);
            const todayDate = new Date(today.getFullYear(), today.getMonth(), today.getDate());
            const startDate = new Date(start.getFullYear(), start.getMonth(), start.getDate());
            const endDate = new Date(end.getFullYear(), end.getMonth(), end.getDate() + 1);
            const isTodayInRange = todayDate >= startDate && todayDate < endDate;
            const isPlannedAndInShift = machine.isPlannedToWork && isTodayInRange && isInShift;
            const isRunning = machine.isRunning ?? machine.isrunning ?? machine.IsRunning ?? false;
            // Tıklanabilirlik sadece plan/vardiya uygunsa
            const isButtonEnabled = isPlannedAndInShift;
            // Arka plan sadece plan/vardiya uygunsa
            const showGreenBg = isPlannedAndInShift;
            // İkon: 
            // - Plan/vardiya uygun değilse: 🔴
            // - Plan/vardiya uygun, sinyal yoksa: ⚫
            // - Plan/vardiya uygun, sinyal varsa: 🟢
            const getMachineStatusIcon = () => {
              if (!isPlannedAndInShift) return '🔴';
              if (isRunning) return '🟢';
              return '⚫';
            };
            // Makineye groupName ekle
            const machineWithGroup = { ...machine, groupName: currentGroupName };
            return (
              <button
                key={machine.id}
                onClick={() => onMachineSelect(machineWithGroup)}
                disabled={!isButtonEnabled}
                style={{
                  background: 'linear-gradient(135deg, #e3e6fa 0%, #c9d6ff 100%)',
                  border: 'none',
                  borderRadius: 24,
                  boxShadow: '0 4px 24px #1976d222, 0 1.5px 8px #0001',
                  padding: 0,
                  margin: 0,
                  cursor: isButtonEnabled ? 'pointer' : 'not-allowed',
                  display: 'flex',
                  flexDirection: 'column',
                  justifyContent: 'center',
                  alignItems: 'center',
                  width: 340,
                  minWidth: 320,
                  maxWidth: 370,
                  minHeight: 440,
                  height: 440,
                  transition: 'box-shadow 0.22s, transform 0.18s',
                  outline: 'none',
                  position: 'relative',
                  boxSizing: 'border-box',
                }}
                onMouseOver={e => {
                  if (isButtonEnabled) {
                    e.currentTarget.style.boxShadow = '0 8px 32px #1976d244, 0 2px 12px #0002';
                    e.currentTarget.style.transform = 'translateY(-4px) scale(1.025)';
                  }
                }}
                onMouseOut={e => {
                  e.currentTarget.style.boxShadow = '0 4px 24px #1976d222, 0 1.5px 8px #0001';
                  e.currentTarget.style.transform = 'none';
                }}
              >
                <div style={{width: '100%', height: '100%', display: 'flex', flexDirection: 'column', justifyContent: 'center', alignItems: 'center'}}>
                  <MachineStatusGauge machineId={machine.id} />
                </div>
              </button>
            );
          })}
        </div>
        <div style={{ display: 'flex', gap: '1.5rem', marginTop: '2.5rem', justifyContent: 'center' }}>
          <button
            className="back-button stepper-nav-btn"
            style={{
              background: 'linear-gradient(135deg, #b71c1c 0%, #d32f2f 100%)',
              color: 'white',
              fontSize: '1rem',
              padding: '10px 18px',
              borderRadius: '12px',
              border: 'none',
              fontWeight: 700,
              boxShadow: '0 2px 8px #0002',
              cursor: 'pointer',
              minWidth: 100
            }}
            onClick={() => {
              if (selectedSubGroup) setSelectedSubGroup(null);
              else {
                setSelectedGroup(null);
              }
            }}
          >
            ← Geri
          </button>
          <button
            className="next-button stepper-nav-btn"
            style={{
              background: 'linear-gradient(135deg, #1976d2 0%, #00c6ff 100%)',
              color: 'white',
              fontSize: '1rem',
              padding: '12px 18px',
              borderRadius: '12px',
              border: 'none',
              fontWeight: 700,
              boxShadow: '0 2px 8px #0002',
              cursor: 'pointer',
              minWidth: 100
            }}
            onClick={() => {
              setSelectedGroup(null);
              setSelectedSubGroup(null);
            }}
          >
            İleri →
          </button>
        </div>
      </>
    );
  }

  // Hiç makine yoksa
  return <div>Makine bulunamadı.</div>;
}
