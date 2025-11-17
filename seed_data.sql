-- Makineler
INSERT INTO Machines (Name, Code, Model, Description, PlcIpAddress, PlcRack, PlcSlot, PlcRunBitAddress, IsActive, CreatedAt)
VALUES 
('Mamut1', 'MAM-001', 'Siemens S7-1500', 'Mamut1 Makinesi', '10.16.3.81', 0, 1, 'DB1.DBX0.0', 1, GETUTCDATE()),
('Mamut2', 'MAM-002', 'Siemens S7-1500', 'Mamut2 Makinesi', '10.16.3.81', 0, 1, 'DB1.DBX0.1', 1, GETUTCDATE()),
('Mamut3', 'MAM-003', 'Siemens S7-1500', 'Mamut3 Makinesi', '10.16.3.81', 0, 1, 'DB1.DBX0.2', 1, GETUTCDATE());

-- Çalışanlar (Department otomatik atanır, sadece ad ve kart no)
INSERT INTO Employees (Name, CardNumber, Department, IsActive, CreatedAt)
VALUES 
('Ahmet Yılmaz', '1234', '', 1, GETUTCDATE()),
('Mehmet Demir', '5678', '', 1, GETUTCDATE()),
('Ayşe Kaya', '9012', '', 1, GETUTCDATE()),
('Fatma Şahin', '3456', '', 1, GETUTCDATE()),
('Ali Öztürk', '7890', '', 1, GETUTCDATE());

-- Vardiya
INSERT INTO Shifts (Name, StartTime, EndTime, Description, IsActive, CreatedAt)
VALUES ('Sabah Vardiyası', '08:00:00', '17:00:00', 'Normal mesai', 1, GETUTCDATE());

