# Import necessary libraries for file handling, database connections, logging, and more
import os  # For file and directory operations
import pickle  # For saving/loading data (serialization)
import gzip  # For compressing/decompressing files
from typing import List, Optional, Tuple, Set  # For type hints to make code clearer
from langchain_community.vectorstores import FAISS  # For storing and searching text embeddings
from langchain_huggingface import HuggingFaceEmbeddings  # For creating text embeddings
from langchain_core.prompts import PromptTemplate  # For creating prompt templates for the language model
from langchain_community.llms import LlamaCpp  # For running the Llama language model
from langchain_core.documents import Document  # For representing text documents
from loguru import logger  # For logging messages and errors
import pyodbc  # For connecting to SQL Server
import hashlib  # For creating unique hashes of questions
import psutil  # For monitoring memory and CPU usage
import sys  # For system operations like exiting
import time  # For measuring execution time
import threading  # For running tasks in parallel
from queue import Queue  # For handling results from threads
from dotenv import load_dotenv  # For loading environment variables from a .env file

# Try to import gzip, exit if not available
try:
    import gzip
except ImportError:
    logger.error("Python's gzip module is not available. Please ensure you're using Python 3.x.")
    sys.exit(1)

# Load environment variables from .env file
load_dotenv()

# Set up logging to a file with rotation (new file every 20 MB, keep for 7 days)
logger.add("chatbot.log", level="INFO", rotation="20 MB", retention="7 days")

# Initialize the embedding model for converting text to vectors
try:
    EMBEDDING_MODEL = HuggingFaceEmbeddings(
        model_name="all-MiniLM-L12-v2",  # Use a lightweight model for embeddings
        model_kwargs={"device": "cpu", "trust_remote_code": False},  # Run on CPU, avoid unsafe code
        encode_kwargs={"batch_size": 8, "normalize_embeddings": True}  # Process 8 texts at a time, normalize vectors
    )
    logger.info("Embedding model initialized successfully")
except Exception as e:
    logger.error(f"Failed to initialize embedding model: {str(e)}")
    raise  # Stop if embedding model fails

# Dictionary to cache frequently asked questions
FAQ_CACHE = {}

# Class to manage a pool of database connections
class ConnectionPool:
    def __init__(self, conn_string: str, max_connections: int = 5):
        self.conn_string = conn_string  # Database connection string
        self.max_connections = max_connections  # Max number of connections to keep
        self.pool = []  # List to store available connections

    # Get a connection from the pool or create a new one
    def get_connection(self):
        try:
            if self.pool:  # If a connection is available, use it
                return self.pool.pop()
            return pyodbc.connect(self.conn_string)  # Create a new connection
        except Exception as e:
            logger.error(f"Failed to get SQL connection: {str(e)}")
            raise

    # Return a connection to the pool or close it if pool is full
    def return_connection(self, conn):
        try:
            if len(self.pool) < self.max_connections:
                self.pool.append(conn)  # Add connection back to pool
            else:
                conn.close()  # Close connection if pool is full
        except Exception as e:
            logger.error(f"Failed to return SQL connection: {str(e)}")
            conn.close()

# Create a connection pool for SQL Server
conn_pool = ConnectionPool(
    "Driver={ODBC Driver 17 for SQL Server};Server=DESKTOP-95F4BI0\\SQLEXPRESS;Database=PolicyManagement;Trusted_Connection=yes;"
)

# Function to log current memory usage
def log_memory_usage():
    process = psutil.Process()  # Get current process
    mem_info = process.memory_info()  # Get memory info
    logger.debug(f"Memory usage: {mem_info.rss / 1024**2:.2f} MB")  # Log memory in MB

# Function to log current CPU usage
def log_cpu_usage():
    cpu_percent = psutil.cpu_percent(interval=1)  # Measure CPU usage over 1 second
    logger.debug(f"CPU usage: {cpu_percent:.2f}%")

# Function to authenticate a user by checking username and password in the database
def authenticate_user(username: str, password: str) -> Optional[dict]:
    conn = None
    try:
        start_time = time.time()
        conn = conn_pool.get_connection()  # Get a database connection
        with conn.cursor() as cursor:
            # Query the database for user details
            cursor.execute(
                "SELECT Username, PositionId, Experience FROM UsersData WHERE Username = ? AND Password = ?",
                (username, password)
            )
            row = cursor.fetchone()  # Get the first matching row
            if not row:
                logger.error(f"User {username} not found or invalid password.")
                return None
            user_data = {
                "username": row[0],
                "position_id": str(row[1]).zfill(2),  # Format PositionId with leading zeros
                "experience": row[2]
            }
            duration = time.time() - start_time
            logger.info(f"User {username} authenticated with PositionId {user_data['position_id']} in {duration:.2f} seconds")
            return user_data
    except Exception as e:
        logger.error(f"Authentication failed: {str(e)}")
        return None
    finally:
        if conn:
            conn_pool.return_connection(conn)  # Return connection to pool

# Function to load policy data from a compressed file
def load_policy_cache() -> Tuple[dict, Set[str]]:
    try:
        start_time = time.time()
        with gzip.open("policy_cache.pkl.gz", "rb") as f:  # Open compressed file
            cache = pickle.load(f)  # Load data

        # Check if cache version is correct
        if cache.get("version") != "1.0":
            raise ValueError(f"Invalid cache version: {cache.get('version')}. Expected 1.0. Rerun precompute.py.")

        # Convert cached data to Documents
        policy_chunks = {
            pid: [Document(**doc) for doc in docs]
            for pid, docs in cache["policy_chunks"].items()
        }
        policy_types = set(cache["policy_types"])  # Get unique policy types
        duration = time.time() - start_time
        logger.info(f"Loaded compressed policy cache with {len(policy_chunks)} PositionIds in {duration:.2f} seconds")
        return policy_chunks, policy_types
    except Exception as e:
        logger.error(f"Failed to load policy cache: {str(e)}")
        raise

# Function to load or create a FAISS index for a specific PositionId
def load_faiss_index(position_id: str) -> FAISS:
    try:
        start_time = time.time()
        index_path = f"faiss_index_policy_{position_id}"  # Path for FAISS index
        if os.path.exists(index_path):
            # Load existing FAISS index
            vectorstore = FAISS.load_local(index_path, EMBEDDING_MODEL, allow_dangerous_deserialization=True)
            logger.info(f"Loaded FAISS index for PositionId {position_id} in {time.time() - start_time:.2f} seconds")
            return vectorstore
        else:
            # Create a new FAISS index if none exists
            logger.warning(f"FAISS index not found for PositionId {position_id}. Creating new index.")
            policy_chunks, _ = load_policy_cache()
            if position_id not in policy_chunks:
                raise ValueError(f"No policies available for PositionId {position_id}")
            docs = policy_chunks[position_id]
            vectorstore = FAISS.from_documents(docs, EMBEDDING_MODEL)  # Create index from documents
            vectorstore.save_local(index_path)  # Save index to disk
            logger.info(f"Created and saved FAISS index for PositionId {position_id} in {time.time() - start_time:.2f} seconds")
            return vectorstore
    except Exception as e:
        logger.error(f"Failed to load or create FAISS index: {str(e)}")
        raise

# Function to generate related questions based on the user's query
def generate_related_questions(question: str, context: str) -> List[str]:
    related_questions = set()
    lower = f"{question.lower()} {context.lower()}"  # Combine question and context for keyword matching

    # Add related questions based on keywords
    if "drug" in lower:
        related_questions.update([
            "What are the consequences of violating the Anti-Drug Policy?",
            "What support is available for employees with drug-related issues?",
            "How often is the Anti-Drug Policy reviewed?"
        ])
    if "harassment" in lower:
        related_questions.update([
            "What is the process for reporting harassment in the workplace?",
            "Who is covered under the Anti-Harassment Policy?",
            "What are the consequences of violating the Anti-Harassment Policy?"
        ])
    if "leave" in lower or "vacation" in lower:
        related_questions.update([
            "How many vacation days can be carried over to the next year?",
            "What is the process for requesting leave?",
            "Are there any restrictions on consecutive leave days?"
        ])
    if "policy" in lower:
        related_questions.update([
            "What policies apply to my role?",
            "How can I report a policy violation?",
            "When are company policies reviewed?"
        ])
    if "accident" in lower or "aciden" in lower:  # Handle typo
        related_questions.update([
            "What is the procedure for reporting a workplace accident?",
            "What support is available for employees involved in an accident?",
            "Are there specific safety policies for preventing accidents?"
        ])
    return list(related_questions)[:3]  # Return up to 3 related questions

# Function to preprocess user queries for consistency
def preprocess_query(question: str) -> str:
    question = question.strip().lower()  # Clean and convert to lowercase
    # Handle vague queries by replacing them with a default
    if question in ["what will it show", "what does it show", "show me"]:
        return "describe the company policies applicable to my role"
    return question

# Function to create a question-answering system
def create_qa_chain(vectorstore: FAISS, model_path: str, position_id: str, all_policy_types: Set[str], username: str) -> callable:
    try:
        start_time = time.time()
        if not os.path.exists(model_path):
            raise FileNotFoundError(f"Model path {model_path} does not exist")

        # Initialize the language model
        llm = LlamaCpp(
            model_path=model_path,  # Path to the model file
            n_ctx=2048,  # Context size
            n_batch=128,  # Batch size for processing
            temperature=0.3,  # Control randomness (lower = more deterministic)
            max_tokens=1024,  # Max output length
            n_threads=4,  # Number of CPU threads
            n_gpu_layers=0,  # No GPU usage
            verbose=True
        )

        # Define the prompt template for the language model
        prompt_template = PromptTemplate(
            input_variables=["context", "question", "username", "position_id"],
            template="""You are a professional HR assistant named PolicyBot. Your job is to help {username} (PositionId: {position_id}) understand company policies.

Using only the information in the policy context below, answer the question clearly and accurately. If no relevant policy exists, say: "No specific policy matches your query. Please rephrase or contact HR for clarification"

Context:
{context}

Question:
{question}

Answer:"""
        )

        # Set up the retriever to find relevant documents
        retriever = vectorstore.as_retriever(
            search_kwargs={"k": 3, "filter": lambda metadata: metadata.get("PositionId") == position_id}
        )

        # Function to extract policy types mentioned in the question
        def extract_mentioned_policies(question: str) -> List[str]:
            question_lower = question.lower()
            return [ptype for ptype in all_policy_types if ptype in question_lower]

        # Function to process a question and return an answer
        def qa_function(question: str) -> Tuple[str, List[str]]:
            result_queue = Queue()  # Queue to store the result
            timed_out = False

            # Inner function to run the query in a thread
            def run_query(query: str):
                try:
                    start_time = time.time()
                    log_memory_usage()
                    log_cpu_usage()
                    processed_query = preprocess_query(query)
                    question_hash = hashlib.sha256(processed_query.encode()).hexdigest()  # Create a unique hash
                    if question_hash in FAQ_CACHE:
                        logger.info(f"Cache hit for question: {processed_query}")
                        result_queue.put((FAQ_CACHE[question_hash]["answer"], FAQ_CACHE[question_hash]["related_questions"]))
                        return

                    # Check if mentioned policies are valid
                    mentioned_policies = extract_mentioned_policies(processed_query)
                    if mentioned_policies and not any(ptype in all_policy_types for ptype in mentioned_policies):
                        answer = f"Sorry, {username}, there is no policy type '{mentioned_policies[0]}' in our records. Please verify the policy name or contact HR."
                        FAQ_CACHE[question_hash] = {"answer": answer, "related_questions": []}
                        result_queue.put((answer, []))
                        return

                    # Search for relevant documents
                    docs_with_scores = vectorstore.similarity_search_with_score(query=processed_query, k=3)
                    docs = [doc for doc, _ in docs_with_scores]
                    if not docs or max(score for _, score in docs_with_scores) < 0.3:
                        logger.warning(f"No relevant policies found for question: {processed_query}")
                        answer = f"No specific policy matches your query, {username}. Please rephrase to focus on company policies or contact HR for clarification."
                        related_questions = generate_related_questions(processed_query, "")
                        FAQ_CACHE[question_hash] = {"answer": answer, "related_questions": related_questions}
                        result_queue.put((answer, related_questions))
                        return

                    # Combine document content for context
                    context = "\n".join([doc.page_content for doc in docs])
                    prompt = prompt_template.format(context=context, question=processed_query, username=username, position_id=position_id)
                    answer = llm.invoke(prompt).strip()  # Get answer from the model
                    if not answer or "no applicable policy" in answer.lower():
                        answer = f"No specific policy matches your query, {username}. Please rephrase or contact HR for clarification."
                    related_questions = generate_related_questions(processed_query, context)
                    FAQ_CACHE[question_hash] = {"answer": answer, "related_questions": related_questions}
                    duration = time.time() - start_time
                    logger.info(f"Generated response for {username} (PositionId: {position_id}) in {duration:.2f} seconds")
                    result_queue.put((answer, related_questions))
                except Exception as e:
                    logger.error(f"Query processing failed: {str(e)}")
                    result_queue.put((f"Sorry, {username}, an error occurred: {str(e)}. Please try again or contact HR.", []))

            # Run the query in a separate thread with a timeout
            thread = threading.Thread(target=run_query, args=(question,))
            thread.daemon = True
            thread.start()
            thread.join(timeout=3000)  # Wait up to 3000 seconds
            if thread.is_alive():
                timed_out = True
                logger.error(f"Query processing timed out for question: {question}")
            if timed_out or result_queue.empty():
                return f"Sorry, {username}, the query took too long to process. Please simplify your question or contact HR.", []
            return result_queue.get()

        logger.info(f"Created QA chain in {time.time() - start_time:.2f} seconds")
        return qa_function
    except Exception as e:
        logger.error(f"Failed to create QA chain: {str(e)}")
        print(f"Error initializing QA system: {str(e)}. Please contact support.")
        return None

# Main function to run the chatbot
def main():
    # Get the model path from environment variables or use a default
    model_path = os.getenv("MODEL_PATH", "models/Phi-3-mini-4k-instruct-v0.3-Q4_K_M.gguf")
    if not os.path.exists(model_path):
        logger.error(f"Model file {model_path} not found.")
        print(f"Model file {model_path} not found. Please download the model.")
        return

    # Load policy cache
    try:
        policy_chunks, all_policy_types = load_policy_cache()
    except Exception as e:
        print(f"Failed to load policy cache: {str(e)}. Run precompute.py first.")
        return

    # Get user credentials
    username = input("Enter username: ").strip()
    password = input("Enter password: ").strip()
    user_data = authenticate_user(username, password)
    if not user_data:
        print("Authentication failed. Exiting.")
        return

    position_id = user_data["position_id"]
    print(f"Welcome, {username}! Position ID: {position_id}")

    # Check if policies exist for the user's role
    if position_id not in policy_chunks or not policy_chunks[position_id]:
        print(f"Sorry, {username}, no policies were found for your role (PositionId: {position_id}). Contact HR to update your role or policies.")
        return

    # Load FAISS index for the user's role
    try:
        vectorstore = load_faiss_index(position_id)
    except Exception as e:
        print(f"Failed to load policies for PositionId {position_id}: {str(e)}.")
        print(f"Available positions: {', '.join(policy_chunks.keys())}")
        return

    # Create the QA system
    qa_chain = create_qa_chain(vectorstore, model_path, position_id, all_policy_types, username)
    if not qa_chain:
        print(f"Sorry, {username}, the system failed to initialize. Please contact support.")
        return

    # Start the chatbot loop
    print("Chatbot ready! Ask your policy-related questions.")
    while True:
        question = input("Enter your question (or 'quit' to exit): ").strip()
        if question.lower() == "quit":
            break
        try:
            answer, related_questions = qa_chain(question)
            print(f"Answer: {answer}\n")
            if related_questions:
                print("Related questions:")
                for i, q in enumerate(related_questions, 1):
                    print(f"{i}. {q}")
                print("Would you like the answer to any of these questions? Enter the number (1-3) or press Enter to continue.")
                choice = input().strip()
                if choice.isdigit() and 1 <= int(choice) <= len(related_questions):
                    selected_question = related_questions[int(choice) - 1]
                    answer, _ = qa_chain(selected_question)
                    print(f"Answer: {answer}\n")
        except Exception as e:
            logger.error(f"Error processing question: {str(e)}")
            print(f"Sorry, {username}, an error occurred: {str(e)}. Please try again or contact HR.")
        finally:
            log_memory_usage()
            log_cpu_usage()

# Run the main function if the script is executed directly
if __name__ == "__main__":
    main()