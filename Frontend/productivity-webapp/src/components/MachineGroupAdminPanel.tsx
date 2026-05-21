
import React, { useEffect, useState } from 'react';

interface MachineGroup {
  id: number;
  name: string;
  parentGroupId?: number | null;
}

const API_URL = '/api/machinegroups';

const MachineGroupAdminPanel: React.FC = () => {
  const [groups, setGroups] = useState<MachineGroup[]>([]);
  const [name, setName] = useState('');
  const [parentGroupId, setParentGroupId] = useState<number | null>(null);
  const [loading, setLoading] = useState(false);
  const [editId, setEditId] = useState<number | null>(null);
  const [editName, setEditName] = useState('');
  const [editParentId, setEditParentId] = useState<number | null>(null);

  const fetchGroups = async () => {
    setLoading(true);
    const res = await fetch(API_URL);
    const data = await res.json();
    setGroups(data);
    setLoading(false);
  };

  useEffect(() => {
    fetchGroups();
  }, []);

  const handleAdd = async (e: React.FormEvent) => {
    e.preventDefault();
    await fetch(API_URL, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ name, parentGroupId }),
    });
    setName('');
    setParentGroupId(null);
    fetchGroups();
  };

  const handleDelete = async (id: number) => {
    await fetch(`${API_URL}/${id}`, { method: 'DELETE' });
    fetchGroups();
  };

  const startEdit = (g: MachineGroup) => {
    setEditId(g.id);
    setEditName(g.name);
    setEditParentId(g.parentGroupId ?? null);
  };

  const cancelEdit = () => {
    setEditId(null);
    setEditName('');
    setEditParentId(null);
  };

  const handleEdit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (editId == null) return;
    await fetch(`${API_URL}/${editId}`, {
      method: 'PUT',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ id: editId, name: editName, parentGroupId: editParentId }),
    });
    cancelEdit();
    fetchGroups();
  };

  return (
    <div>
      <h2>Makine Grupları Yönetimi</h2>
      <form onSubmit={handleAdd} style={{ marginBottom: 18, display: 'flex', gap: 8, alignItems: 'center' }}>
        <input
          value={name}
          onChange={e => setName(e.target.value)}
          placeholder="Grup Adı"
          required
          style={{
            background: '#333', color: '#eee', border: '2px solid #444', borderRadius: 7, padding: '7px 12px', fontSize: 15, minWidth: 120
          }}
        />
        <select
          value={parentGroupId ?? ''}
          onChange={e => setParentGroupId(e.target.value ? Number(e.target.value) : null)}
          style={{
            background: '#333', color: '#eee', border: '2px solid #444', borderRadius: 7, padding: '7px 12px', fontSize: 15, minWidth: 120
          }}
        >
          <option value="">Üst Grup Yok</option>
          {groups.map(g => (
            <option key={g.id} value={g.id}>{g.name}</option>
          ))}
        </select>
        <button
          type="submit"
          style={{
            background: '#18181b',
            color: '#a78bfa',
            border: 'none',
            borderRadius: 12,
            fontWeight: 700,
            fontSize: 16,
            padding: '7px 22px',
            marginLeft: 8,
            display: 'flex',
            alignItems: 'center',
            gap: 7,
            boxShadow: '0 2px 8px #0001',
            cursor: 'pointer',
            transition: 'background 0.2s, color 0.2s',
          }}
          onMouseOver={e => { e.currentTarget.style.background = '#a78bfa'; e.currentTarget.style.color = '#18181b'; }}
          onMouseOut={e => { e.currentTarget.style.background = '#18181b'; e.currentTarget.style.color = '#a78bfa'; }}
        >
          <span style={{ fontSize: 19, marginRight: 2 }}>➕</span> Ekle
        </button>
      </form>
      {loading ? (
        <div>Yükleniyor...</div>
      ) : (
        <table border={1} cellPadding={6} style={{ borderCollapse: 'collapse', width: '100%', background: '#fff' }}>
          <thead>
            <tr>
              <th>ID</th>
              <th>Ad</th>
              <th>Üst Grup</th>
              <th>İşlemler</th>
            </tr>
          </thead>
          <tbody>
            {groups.map(g => (
              <tr key={g.id}>
                <td>{g.id}</td>
                <td>
                  {editId === g.id ? (
                    <form onSubmit={handleEdit} style={{ display: 'inline' }}>
                      <input
                        value={editName}
                        onChange={e => setEditName(e.target.value)}
                        required
                      />
                      <select
                        value={editParentId ?? ''}
                        onChange={e => setEditParentId(e.target.value ? Number(e.target.value) : null)}
                      >
                        <option value="">Üst Grup Yok</option>
                        {groups.filter(pg => pg.id !== g.id).map(pg => (
                          <option key={pg.id} value={pg.id}>{pg.name}</option>
                        ))}
                      </select>
                      <button type="submit">Kaydet</button>
                      <button type="button" onClick={cancelEdit}>İptal</button>
                    </form>
                  ) : (
                    g.name
                  )}
                </td>
                <td>{groups.find(pg => pg.id === g.parentGroupId)?.name || '-'}</td>
                <td style={{ minWidth: 120, textAlign: 'center' }}>
                  {editId === g.id ? null : (
                    <div style={{ display: 'flex', gap: 6, justifyContent: 'center' }}>
                      <button
                        onClick={() => startEdit(g)}
                        style={{
                          background: '#fff',
                          border: '1.5px solid #ff9800',
                          color: '#ff9800',
                          borderRadius: 7,
                          fontSize: 13,
                          padding: '4px 10px',
                          fontWeight: 600,
                          cursor: 'pointer',
                          display: 'flex',
                          alignItems: 'center',
                          gap: 4,
                          transition: 'background 0.2s, color 0.2s',
                        }}
                        onMouseOver={e => { (e.currentTarget.style.background = '#ff9800'); e.currentTarget.style.color = '#fff'; }}
                        onMouseOut={e => { (e.currentTarget.style.background = '#fff'); e.currentTarget.style.color = '#ff9800'; }}
                      >
                        <span style={{ fontSize: 15 }}>✏️</span> Düzenle
                      </button>
                      <button
                        onClick={() => handleDelete(g.id)}
                        style={{
                          background: '#fff',
                          border: '1.5px solid #e53935',
                          color: '#e53935',
                          borderRadius: 7,
                          fontSize: 13,
                          padding: '4px 10px',
                          fontWeight: 600,
                          cursor: 'pointer',
                          display: 'flex',
                          alignItems: 'center',
                          gap: 4,
                          transition: 'background 0.2s, color 0.2s',
                        }}
                        onMouseOver={e => { (e.currentTarget.style.background = '#e53935'); e.currentTarget.style.color = '#fff'; }}
                        onMouseOut={e => { (e.currentTarget.style.background = '#fff'); e.currentTarget.style.color = '#e53935'; }}
                      >
                        <span style={{ fontSize: 15 }}>🗑️</span> Sil
                      </button>
                    </div>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </div>
  );
};

export default MachineGroupAdminPanel;
