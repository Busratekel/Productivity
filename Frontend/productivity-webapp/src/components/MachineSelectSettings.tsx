import React, { useState, useEffect } from 'react';

interface MachineSelectSettingsProps {
  machines: { id: number; name: string }[];
  selectedMachineId: number | null;
  onSelect: (id: number) => void;
}

const MachineSelectSettings: React.FC<MachineSelectSettingsProps> = ({ machines, selectedMachineId, onSelect }) => {
  const [localId, setLocalId] = useState<number | null>(selectedMachineId);

  useEffect(() => {
    setLocalId(selectedMachineId);
  }, [selectedMachineId]);

  return (
    <div style={{ padding: 24, background: '#fff', borderRadius: 16, boxShadow: '0 2px 16px #0001', minWidth: 320 }}>
      <h2 style={{ marginBottom: 16 }}>Bu Bilgisayar Hangi Makineye Ait?</h2>
      <select
        value={localId ?? ''}
        onChange={e => {
        const val = e.target.value;
        if (val === "") {
            setLocalId(null);
            onSelect(null); // Hiçbir makineye atama
        } else {
            const num = Number(val);
            setLocalId(num);
            onSelect(num);
        }
        }}
        style={{ fontSize: 18, padding: 8, borderRadius: 8, width: '100%' }}
      >
        <option value="">Hiçbir Makineye Atama</option>
        <option value="">Makine Seçiniz</option>
        {machines.map(m => (
          <option key={m.id} value={m.id}>{m.name}</option>
        ))}
      </select>
      <div style={{ marginTop: 16, color: '#666', fontSize: 14 }}>
        Seçiminiz bu bilgisayarda kaydedilecek ve sadece bu makineyle ilgili uyarılar gösterilecek.
      </div>
    </div>
  );
};

export default MachineSelectSettings;
