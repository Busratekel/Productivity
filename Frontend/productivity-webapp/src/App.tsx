import React from 'react';
import { BrowserRouter as Router, Routes, Route } from 'react-router-dom';
import AdminPanel from './components/AdminPanel';
import WorkerInterface from './components/WorkerInterface';
import './App.css';

function App() {
  return (
    <Router>
      <div className="app">
        <Routes>
          <Route path="/" element={<WorkerInterface />} />
          <Route path="/admin" element={<AdminPanel />} />
          <Route path="/worker" element={<WorkerInterface />} />
        </Routes>
      </div>
    </Router>
  );
}

export default App;