
import React, { useEffect, useState } from "react";
import MachineStatusGauge from "./MachineStatusGauge";
import axios from "axios";

interface MachineSummary {
  machineId: number;
  name: string;
  groupId?: number;
}

interface AllMachinesStatusPanelProps {
  groupId?: number | null;
  groupName?: string | null;
}

const AllMachinesStatusPanel: React.FC<AllMachinesStatusPanelProps> = ({ groupId, groupName }) => {
  const [machines, setMachines] = useState<MachineSummary[]>([]);

  useEffect(() => {
    let isMounted = true;
    const fetchMachines = () => {
      axios.get("/api/machines").then((res) => {
        if (isMounted) {
          setMachines(res.data.map((m: any) => ({ machineId: m.id, name: m.name, groupId: m.groupId })));
        }
      });
    };
    fetchMachines();
    const interval = setInterval(fetchMachines, 10000); // 10 saniyede bir yenile
    return () => { isMounted = false; clearInterval(interval); };
  }, []);

  // Eğer groupId veya groupName varsa, sadece o gruba ait makineleri göster
  let filteredMachines = machines;
  if (groupId) {
    filteredMachines = machines.filter(m => m.groupId === groupId);
  } else if (groupName) {
    filteredMachines = machines.filter(m => m.name && m.name.toLowerCase().includes(groupName.toLowerCase()));
  }

  return (
    <div style={{
      display: "flex",
      flexWrap: "wrap",
      gap: 22,
      justifyContent: "center",
      background: "rgba(255,255,255,0.85)",
      border: "2px solid #d1d5db",
      borderRadius: 24,
      boxShadow: "0 4px 32px #0002",
      padding: 32,
      maxWidth: 1700
    }}>
      {filteredMachines.map((m) => (
        <div key={m.machineId} style={{ minWidth: 350, maxWidth: 400 }}>
          <MachineStatusGauge machineId={m.machineId} />
        </div>
      ))}
    </div>
  );
};

export default AllMachinesStatusPanel;
