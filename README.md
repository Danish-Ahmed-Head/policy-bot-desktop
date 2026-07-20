# PolicyBot Desktop — HR Policy Assistant (C# WPF)

A Windows desktop application for HR policy management and employee assistance. Built with C# WPF, Firebase Firestore, and SQL Server. This is the desktop version of the PolicyBot system — employees and admins use a native Windows app instead of a web browser.

---

## What Does It Do?

- Employees open the app, log in, and ask questions about company HR policies
- The system knows which policies apply to their role and shows only relevant information
- HR managers can view, update, and sync policy data
- All data syncs between Firebase Firestore (cloud) and a local SQL Server database
- Admins get a separate dashboard with full management controls

---

## Screenshots

| Screen | Description |
|---|---|
| Login | Secure login for employees and admins |
| Employee Dashboard | Chat interface for asking policy questions |
| Admin Dashboard | Policy management and user administration |
| HR Window | HR-specific views and reporting |

---

## Tech Stack

| Technology | Purpose |
|---|---|
| C# (.NET Framework) | Core programming language |
| WPF (Windows Presentation Foundation) | Desktop UI framework |
| XAML | UI layout and styling |
| Firebase Firestore | Cloud database (real-time policy sync) |
| SQL Server | Local database |
| Google.Cloud.Firestore | Firebase SDK for .NET |
| gRPC / Protocol Buffers | Firestore communication |

---

## Project Structure

```
!bot/
├── MainWindow.xaml / .cs        # App entry point and main navigation
├── LoginWindow.xaml / .cs       # Login screen (if separate)
├── AdminWindow.xaml / .cs       # Admin dashboard — manage users and policies
├── EmployeeWindow.xaml / .cs    # Employee chatbot interface
├── HRWindow.xaml / .cs          # HR manager view
├── App.xaml / .cs               # Application-level config
├── FirestoreService.cs          # All Firebase Firestore read/write operations
├── FirestoreToSqlService.cs     # Sync data from Firestore to SQL Server
├── DynamicFirestoreToSqlSync.cs # Auto-sync any Firestore collection to SQL
├── SQLService.cs                # SQL Server queries and operations
├── SqlChangeDetector.cs         # Detect changes in SQL and push to Firestore
├── PolicySyncManager.cs         # Orchestrate policy sync between cloud and local
├── Services/                    # Additional service classes
├── Properties/                  # Assembly info and app settings
├── packages/                    # NuGet packages
├── protos/                      # Protocol Buffer definitions for gRPC
└── bot.sln                      # Visual Studio solution file
```

---

## Prerequisites

### Required Software
1. **Visual Studio 2022** (Community edition is free)
   - Download: https://visualstudio.microsoft.com/
   - Install with: **.NET desktop development** workload
2. **SQL Server** (Express edition is free)
   - Download: https://www.microsoft.com/en-us/sql-server/sql-server-downloads
3. **SQL Server Management Studio (SSMS)** — to view and manage the database
   - Download: https://aka.ms/ssmsfullsetup
4. **.NET Framework 4.7.2 or later** (usually included with Windows)

### Required Accounts / Keys
- **Firebase project** with Firestore enabled
- Firebase service account key (JSON file) — see Setup below

---

## Setup & Installation

### Step 1 — Clone or download the project
```bash
git clone https://github.com/Danish-Ahmed-Head/repository.git
cd repository
```

### Step 2 — Set up Firebase

1. Go to [Firebase Console](https://console.firebase.google.com/)
2. Create a new project (or use an existing one)
3. Enable **Firestore Database** (Start in test mode for development)
4. Go to **Project Settings → Service Accounts**
5. Click **"Generate new private key"** — this downloads a JSON file
6. **Rename the file** to match what the code expects, or update the path in `FirestoreService.cs`
7. Place the JSON file in the project root folder

> The project currently contains two service account files:
> - `pacific-attic-399403-3827a73aafbe.json`
> - `pacific-attic-399403-ce68c068d6e1.json`
>
> **Important**: Never commit real service account keys to GitHub. Replace these with your own.

### Step 3 — Set up SQL Server

1. Open **SQL Server Management Studio (SSMS)**
2. Connect to your local SQL Server instance (usually `localhost` or `.\SQLEXPRESS`)
3. Create a new database called `PolicyDB` (or update the connection string in `SQLService.cs`)
4. The app will create the necessary tables on first run

### Step 4 — Open in Visual Studio

1. Open Visual Studio 2022
2. Click **"Open a project or solution"**
3. Navigate to the project folder and open `bot.sln`
4. Wait for NuGet packages to restore automatically
5. If packages don't restore: right-click the solution → **"Restore NuGet Packages"**

### Step 5 — Update connection strings

In `SQLService.cs`, find the connection string and update it to match your SQL Server:
```csharp
// Example connection string
string connectionString = "Server=localhost;Database=PolicyDB;Integrated Security=True;";
```

In `FirestoreService.cs`, confirm the path to your Firebase JSON key file.

### Step 6 — Build and Run

1. Press **F5** (or click the green "Start" button) in Visual Studio
2. The app will compile and launch

---

## User Roles

### Employee
- Log in with username and password
- View policies that apply to their job position
- Ask questions through the chat interface
- View their conversation history

### Admin
- Full access to all policies
- Add, edit, and delete user accounts
- Upload and manage policy documents
- View all employee chat histories
- Sync data between Firestore and SQL Server

### HR Manager
- Dedicated HR window with reporting tools
- View policy compliance and employee queries
- Manage HR-specific policies

---

## How Data Sync Works

The app keeps two databases in sync:

```
Firebase Firestore (Cloud) ←──────────────────→ SQL Server (Local)
     Real-time updates                              Fast local queries
     Accessible from anywhere                       Works offline
```

- `FirestoreToSqlService.cs` — pulls data from Firestore and saves to SQL
- `SqlChangeDetector.cs` — watches for changes in SQL and pushes to Firestore
- `PolicySyncManager.cs` — manages the sync schedule and conflict resolution
- `DynamicFirestoreToSqlSync.cs` — automatically syncs any collection without hardcoding table names

---

## Features

- **Role-based access** — employees see only what applies to them
- **Real-time sync** — policy updates reflect immediately across all users
- **Offline support** — SQL Server local cache works without internet
- **Chat history** — all questions and answers are saved per user
- **Admin controls** — full CRUD for users and policies
- **Clean WPF UI** — native Windows look and feel with custom styling

---

## Troubleshooting

| Problem | Solution |
|---|---|
| Firebase authentication error | Check your service account JSON file path and permissions |
| SQL Server connection failed | Make sure SQL Server service is running: `net start MSSQLSERVER` |
| NuGet packages missing | Right-click solution → Restore NuGet Packages |
| App crashes on startup | Check the Output window in Visual Studio for error details |
| Firestore permission denied | Check Firestore rules in Firebase Console (set to test mode for development) |
| gRPC errors | Make sure .NET Framework 4.7.2+ is installed |

---

## Known Limitations

- Passwords are currently stored/compared in plain text — hashing should be added before production
- Service account JSON files should be stored securely (not in the repository)
- The SQL Server connection string is hardcoded — should be moved to a config file

---

## Related Projects

This desktop app is part of the **PolicyBot FYP system**. The web version is also available:

- **Web Version (MERN Stack)**: [mern-policy-app](https://github.com/MUHAMMADUSAMA64874/mern-policy-app)
  - React frontend + Node.js backend + Python AI chatbot
  - Runs in any web browser
  - Same database (MongoDB/Firestore) as this desktop app

---

## Built With

This project was built as a **Final Year Project (FYP)** at KIET (Karachi Institute of Economics and Technology).

- **Developer**: Danish Ahmed
- **Institution**: KIET
- **Year**: 2025–2026
- **Project Type**: HR Policy Management System with AI Chatbot

---

## License

All rights reserved. This project was developed as a Final Year Project and is not licensed for commercial use without permission.
