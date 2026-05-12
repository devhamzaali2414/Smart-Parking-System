Smart Parking Management System

AI Semester Project (Fall 2025)

Project Overview

The Smart Parking Management System is an intelligent parking solution that integrates multiple Artificial Intelligence techniques to optimize parking slot allocation and vehicle routing. The system provides real-time decision-making using:

A* Search for optimal pathfinding

Reinforcement Learning (Q-Learning) for adaptive slot selection

Fuzzy Logic for crowdiness assessment and uncertainty handling

Group Information

Project Name: Smart Parking Management System

Course: Artificial Intelligence – Semester Project

Semester: Fall 2025

Group Size: 2 Students

Repository Type: Public Git Repository

AI Techniques Used
1. A* Search Algorithm (Informed Search)

Purpose
Finds the optimal path from the parking entry point to the selected parking slot.

Key Features

Guarantees shortest path using an admissible heuristic

Uses Euclidean distance for efficient search

Tracks expanded nodes for performance analysis

2. Reinforcement Learning (Q-Learning)

Purpose
Selects the most suitable parking slot based on learned experience.

Key Features

Tabular Q-learning with ε-greedy exploration

Learns optimal slot selection over time

Saves and loads trained Q-table

Provides explainability via top-K Q-values

3. Fuzzy Logic System

Purpose
Evaluates parking area crowdiness using linguistic reasoning.

Key Features

Mamdani-style fuzzy inference system

Linguistic variables: Low, Medium, High occupancy

Produces a crisp crowdiness score using defuzzification

Improves explainability and human-like reasoning

System Architecture
+--------------------------------------------------+
|                  CLIENT LAYER                    |
|--------------------------------------------------|
|  C# WPF Application                              |
|  - Parking Grid Visualization                   |
|  - Vehicle Animation                            |
|  - User Interaction                             |
|  - Performance Metrics                          |
+---------------------------+----------------------+
                            |
                            | HTTP REST API (JSON)
                            v
+--------------------------------------------------+
|               APPLICATION LAYER                  |
|--------------------------------------------------|
|  Python FastAPI Backend                          |
|  - Request Routing                              |
|  - State Management                             |
|  - Response Formatting                          |
+---------------------------+----------------------+
                            |
                            v
+--------------------------------------------------+
|              AI ALGORITHM LAYER                  |
|--------------------------------------------------|
|  A* Search     |  Q-Learning     |  Fuzzy Logic  |
|  Pathfinding   |  Slot Selection |  Crowdiness  |
+---------------------------+----------------------+
                            |
                            v
+--------------------------------------------------+
|                    DATA LAYER                    |
|--------------------------------------------------|
|  - RL Model Storage (JSON)                       |
|  - Training Environment                          |
|  - Grid State Representation                    |
+--------------------------------------------------+
Directory Structure
smart-parking/
├── docs/
│   ├── proposal.md
│   ├── proposal.pdf
│   └── system_design.md
├── src/
│   ├── backend/
│   │   ├── app.py
│   │   ├── a_star.py
│   │   ├── rl_agent.py
│   │   ├── fuzzy.py
│   │   ├── dataset.py
│   │   ├── eval.py
│   │   ├── models/
│   │   └── tests/
│   └── frontend/
│       └── SmartParkingUI/
│           ├── MainWindow.xaml
│           ├── MainWindow.xaml.cs
│           └── Images/
├── results/
│   ├── evaluation_report.md
│   └── graphs/
├── requirements.txt
└── README.md
Setup Instructions
Prerequisites

Python 3.10 or higher

.NET 8.0 (for C# frontend)

pip (Python package manager)

Backend Setup
cd src/backend
python -m venv venv
Activate environment:
# Windows
venv\Scripts\activate
Run backend server:
uvicorn app:app --reload --port 8000
Frontend Setup
cd src/frontend/SmartParkingUI


Open SmartParkingUI.sln in Visual Studio

Ensure .NET 8.0 SDK is installed

Press F5 to run
Running the System

Start backend server

Launch C# WPF frontend

Click Add Car to simulate vehicle arrival

Observe:

Slot selection

Pathfinding

Explainability panel

Performance metrics

API Endpoints
POST /astar

Computes optimal path using A*.

POST /simulate/arrival

Runs full parking simulation with AI decision-making.

POST /train

Trains the reinforcement learning agent.

Evaluation Metrics

Execution Time (ms)

Path Optimality

Success Rate

RL Convergence

Memory Usage

Fuzzy Logic Accuracy

Detailed results are available in results/evaluation_report.md.

Key Features

Multi-AI integration

Real-time visualization

Explainable AI decisions

Modular architecture

Persistent reinforcement learning

Future Enhancements

Genetic Algorithm for layout optimization

Multi-agent reinforcement learning

IoT sensor integration

Mobile application interface

Predictive parking demand analytics

Academic Integrity

This project is original academic work. All libraries and tools used are properly documented and cited.

License

This project is intended for educational use only.

Note: Backend must be running before starting the frontend for full functionality.