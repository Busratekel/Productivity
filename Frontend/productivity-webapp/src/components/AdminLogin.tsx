import React, { useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { API_BASE_URL } from '../config/apiBase';

interface AdminLoginProps {
  onLogin: (isAuthenticated: boolean) => void;
}

const AdminLogin: React.FC<AdminLoginProps> = ({ onLogin }) => {
  const [username, setUsername] = useState('');
  const [password, setPassword] = useState('');
  const [error, setError] = useState('');
  const [loading, setLoading] = useState(false);
  const navigate = useNavigate();

  const handleLogin = async (e: React.FormEvent) => {
    e.preventDefault();

    if (!username.trim() || !password.trim()) {
      setError('Kullanıcı adı ve şifre gereklidir.');
      return;
    }

    setLoading(true);
    setError('');

    try {
      const response = await fetch(`${API_BASE_URL}/auth/login`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ username: username.trim(), password }),
      });

      if (response.ok) {
        const data = await response.json();
        localStorage.setItem('adminAuth', 'true');
        localStorage.setItem('adminUser', data.username);
        localStorage.setItem('adminUserId', String(data.id));
        onLogin(true);
        navigate('/admin');
      } else {
        setError('Kullanıcı adı veya şifre hatalı.');
      }
    } catch (err) {
      setError('Giriş yapılırken bir hata oluştu.');
      console.error('Giriş hatası:', err);
    } finally {
      setLoading(false);
    }
  };

  return (
    <div className="admin-login-shell">
      <aside className="admin-login-brand" aria-hidden="true">
        <div className="admin-login-brand-glow admin-login-brand-glow--one" />
        <div className="admin-login-brand-glow admin-login-brand-glow--two" />
        <div className="admin-login-brand-inner">
          <div className="admin-login-logo">P</div>
          <h2>Productivity</h2>
          <p>Üretim ve verimlilik yönetim sistemi</p>
          <ul className="admin-login-features">
            <li>Makine ve çalışan performans takibi</li>
            <li>Vardiya, mola ve rapor yönetimi</li>
            <li>Canlı üretim ve PLC izleme</li>
          </ul>
        </div>
      </aside>

      <main className="admin-login-main">
        <div className="admin-login-card">
          <div className="admin-login-header">
            <span className="admin-login-badge">Yönetici Paneli</span>
            <h1>Giriş Yap</h1>
            <p>Hesabınızla yönetim paneline erişin</p>
          </div>

          {error && <div className="admin-login-error">{error}</div>}

          <form className="admin-login-form" onSubmit={handleLogin}>
            <div className="admin-login-field">
              <label htmlFor="admin-username">Kullanıcı Adı</label>
              <input
                id="admin-username"
                type="text"
                value={username}
                onChange={(e) => setUsername(e.target.value)}
                placeholder="Kullanıcı adınız"
                autoComplete="username"
              />
            </div>

            <div className="admin-login-field">
              <label htmlFor="admin-password">Şifre</label>
              <input
                id="admin-password"
                type="password"
                value={password}
                onChange={(e) => setPassword(e.target.value)}
                placeholder="Şifreniz"
                autoComplete="current-password"
              />
            </div>

            <button type="submit" className="admin-login-submit" disabled={loading}>
              {loading ? 'Giriş yapılıyor...' : 'Panele Giriş Yap'}
            </button>
          </form>

          <p className="admin-login-footnote">
            Şifre ve kullanıcı işlemleri panel içinden yönetilir.
          </p>
        </div>
      </main>
    </div>
  );
};

export default AdminLogin;
