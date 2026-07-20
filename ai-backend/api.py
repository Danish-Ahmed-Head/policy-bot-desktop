# Import required libraries for building the FastAPI application
import os
# FastAPI framework for creating the API
from fastapi import FastAPI, HTTPException
# Middleware for handling Cross-Origin Resource Sharing (CORS)
from fastapi.middleware.cors import CORSMiddleware
# Pydantic for defining data models for request validation
from pydantic import BaseModel
# Import custom chatbot utilities for policy processing and database connection
from chatbot import load_policy_cache, load_faiss_index, create_qa_chain, ConnectionPool
# UUID for generating unique session IDs (though not used directly here)
import uuid
# Load environment variables from a .env file
from dotenv import load_dotenv
# Datetime for handling session expiration timestamps
from datetime import datetime
# Logging library for tracking API activity and errors
from loguru import logger
# Time module (imported but included for potential timing operations)
import time

# Configure logging to write to a log file with rotation and retention policies
logger.add("api.log", level="INFO", rotation="20 MB", retention="7 days")

# Load environment variables from .env file
load_dotenv()

# Initialize the FastAPI application
app = FastAPI()

# Enable CORS to allow requests from any origin, supporting C# desktop apps
app.add_middleware(
    CORSMiddleware,
    allow_origins=["*"],  # Allow all origins
    allow_credentials=True,  # Allow credentials in requests
    allow_methods=["*"],  # Allow all HTTP methods
    allow_headers=["*"],  # Allow all headers
)

# Define global configuration
# Set the path from environment or use a default model path
MODEL_PATH = os.getenv("MODEL_PATH", "models/Phi-3-mini-4k-instruct-v0.3-Q4_K_M.gguf")
# Load policy cache and policy types at startup
try:
    policy_chunks, all_policy_types = load_policy_cache()
    logger.info("Policy cache loaded successfully")
except Exception as e:
    # Log and raise an error if cache loading fails
    logger.error(f"Failed to load policy cache: {str(e)}")
    raise

# Initialize a connection pool for SQL Server database connections
conn_pool = ConnectionPool(
    "Driver={ODBC Driver 17 for SQL Server};Server=DESKTOP-95F4BI0\\SQLEXPRESS;Database=PolicyManagement;Trusted_Connection=yes;"
)

# Dictionary to store active chat sessions
active_sessions = {}

# === Request Models ===

# Pydantic model for initializing a chat session
class InitChatRequest(BaseModel):
    session_id: str  # Unique session identifier
    position_id: str  # Employee position ID

# Pydantic model for sending a question
class ChatRequest(BaseModel):
    session_id: str  # Session identifier
    question: str  # User's question

# === Endpoints ===

# Function to clean up expired sessions
def cleanup_sessions():
    expired = []  # List to store expired session IDs
    # Iterate through active sessions
    for sid, session in active_sessions.items():
        # Check if session is older than 1 hour (3600 seconds)
        if (datetime.now() - session["created_at"]).total_seconds() > 3600:  # 1 hour
            expired.append(sid)
    # Remove expired sessions
    for sid in expired:
        del active_sessions[sid]
        logger.info(f"Cleaned up expired session: {sid}")

# Endpoint to initialize a chat session
@app.post("/chat")
async def initialize_chat(data: InitChatRequest):
    cleanup_sessions()  # Clean up expired sessions
    try:
        # Validate the position_id against the loaded policy chunks
        if data.position_id not in policy_chunks:
            raise ValueError(f"Invalid PositionId: {data.position_id}")

        # Load the FAISS vector store for the position_id
        vectorstore = load_faiss_index(data.position_id)
        # Create a question-answering function
        qa_function = create_qa_chain(
            vectorstore,
            MODEL_PATH,
            data.position_id,
            all_policy_types,
            "Employee"  # Placeholder username
        )

        # Register the session in active_sessions
        active_sessions[data.session_id] = {
            "qa_function": qa_function,
            "username": "Employee",
            "position_id": data.position_id,
            "created_at": datetime.now()
        }

        # Log session initialization
        logger.info(f"Initialized session {data.session_id} for PositionId {data.position_id}")
        # Return success response
        return {
            "answer": f"Policy assistant initialized for Position ID {data.position_id}",
            "session_id": data.session_id
        }

    except Exception as e:
        # Log and raise an HTTP exception if initialization fails
        logger.error(f"Initialization failed: {str(e)}")
        raise HTTPException(status_code=500, detail=f"Initialization failed: {str(e)}")

# Endpoint to handle user questions
@app.post("/ask")
async def ask_question(data: ChatRequest):
    cleanup_sessions()  # Clean up expired sessions
    # Retrieve the session from active_sessions
    session = active_sessions.get(data.session_id)
    if not session:
        # Log and raise an error if session is invalid or expired
        logger.warning(f"Invalid session_id: {data.session_id}")
        raise HTTPException(status_code=401, detail="Invalid or expired session")

    try:
        # Get the question-answering function from the session
        qa_function = session["qa_function"]
        # Process the question and get answer and related questions
        answer, related = qa_function(data.question)

        # Log the conversation to the database
        store_conversation(
            username=session["username"],
            position_id=session["position_id"],
            question=data.question,
            answer=answer,
            session_id=data.session_id
        )

        # Log the processed question
        logger.info(f"Processed question for session {data.session_id}: {data.question}")
        # Return the answer and related questions
        return {
            "answer": answer,
            "related_questions": related
        }
    except Exception as e:
        # Log and raise an HTTP exception if question processing fails
        logger.error(f"Error during QA: {str(e)}")
        raise HTTPException(status_code=500, detail=f"Error during QA: {str(e)}")

# === Utility Functions ===

# Function to store conversation in the SQL Server database
def store_conversation(username: str, position_id: str, question: str, answer: str, session_id: str):
    conn = None
    try:
        # Get a connection from the pool
        conn = conn_pool.get_connection()
        cursor = conn.cursor()
        # Execute INSERT query to log conversation
        cursor.execute("""
            INSERT INTO PromptHistory 
            (UserQuery, BotResponse, DateCreated, SessionID, PolicyName, PositionId, ExperienceRange, Username, QueryDate)
            VALUES (?, ?, GETDATE(), ?, ?, ?, ?, ?, GETDATE())
        """, (
            question, answer, session_id, "N/A", position_id, "N/A", username
        ))
        # Commit the transaction
        conn.commit()
        logger.info(f"Logged conversation for session {session_id}")
    except Exception as e:
        # Log error if logging fails
        logger.error(f"Failed to log conversation: {str(e)}")
    finally:
        # Return the connection to the pool
        if conn:
            conn_pool.return_connection(conn)

# Entry point to run the FastAPI server
if __name__ == "__main__":
    # Import uvicorn to run the server
    import uvicorn
    # Run the server on host 0.0.0.0 and port 8000
    uvicorn.run(app=app, host="0.0.0.0", port=8000)



# Find and kill in one command
#Get-NetTCPConnection -LocalPort 8000 | Select-Object OwningProcess | ForEach-Object { Stop-Process -Id $_.OwningProcess -Force }