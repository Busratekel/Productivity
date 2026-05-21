import React, { useState } from 'react';

// Tree data for Dokuma
export const dokumaTree = [
  {
    label: 'Endüstriyel Üretim',
    key: 'endu',
    children: [
      {
        label: 'NSC Grubu',
        key: 'nsc',
        children: [
          { label: 'NSC-1', key: 'nsc-1', isMachine: true },
          { label: 'NSC-2', key: 'nsc-2', isMachine: true }
        ]
      }
    ]
  },
  {
    label: 'Ev Tekstili',
    key: 'evteks',
    children: []
  }
];

// Interactive TreeView
export const TreeView = ({ data, onMachineSelect }) => {
  const [expanded, setExpanded] = useState({});

  const handleToggle = (key) => {
    setExpanded(prev => ({ ...prev, [key]: !prev[key] }));
  };

  return (
    <ul style={{ color: 'white', fontSize: '1.1rem', marginLeft: 20, listStyle: 'none', paddingLeft: 0 }}>
      {data.map((node, idx) => (
        <li key={node.key || idx} style={{ marginBottom: 4 }}>
          {node.children && node.children.length > 0 ? (
            <span
              style={{ cursor: 'pointer', fontWeight: 'bold', userSelect: 'none' }}
              onClick={() => handleToggle(node.key)}
            >
              {expanded[node.key] ? '▼ ' : '► '} {node.label}
            </span>
          ) : node.isMachine ? (
            <span
              style={{ cursor: 'pointer', color: '#90caf9', marginLeft: 18 }}
              onClick={() => onMachineSelect && onMachineSelect(node)}
            >
              🖲 {node.label}
            </span>
          ) : (
            <span>{node.label}</span>
          )}
          {node.children && node.children.length > 0 && expanded[node.key] && (
            <TreeView data={node.children} onMachineSelect={onMachineSelect} />
          )}
        </li>
      ))}
    </ul>
  );
};
