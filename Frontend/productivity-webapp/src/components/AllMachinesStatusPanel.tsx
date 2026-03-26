import React, { useEffect, useState } from "react";
import MachineStatusGauge from "./MachineStatusGauge";
import axios from "axios";

interface MachineSummary {
  machineId: number;
  name: string;
}

const AllMachinesStatusPanel: React.FC = () => {
  const [machines, setMachines] = useState<MachineSummary[]>([]);

  useEffect(() => {
    let isMounted = true;
    const fetchMachines = () => {
      axios.get("/api/machines").then((res) => {
        if (isMounted) {
          setMachines(res.data.map((m: any) => ({ machineId: m.id, name: m.name })));
        }
      });
    };
    fetchMachines();
    const interval = setInterval(fetchMachines, 10000); // 10 saniyede bir yenile
    return () => { isMounted = false; clearInterval(interval); };
  }, []);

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
      {machines.map((m) => (
        <div key={m.machineId} style={{ minWidth: 350, maxWidth: 400 }}>
          <MachineStatusGauge machineId={m.machineId} />
        </div>
      ))}
    </div>
  );
};

export default AllMachinesStatusPanel;
