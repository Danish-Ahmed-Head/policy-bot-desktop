# Import necessary libraries for file handling, data processing, and async operations
import os
import json
import pickle
import hashlib
import gzip
import asyncio
# Import typing for type hints to improve code clarity
from typing import List, Dict, Set, Tuple
# Import Google Cloud Firestore for database operations
from google.cloud import firestore
from google.cloud.firestore_v1.async_client import AsyncClient
# Import LangChain libraries for vector storage, embeddings, document loading, and text splitting
from langchain_community.vectorstores import FAISS
from langchain_huggingface import HuggingFaceEmbeddings
from langchain_community.document_loaders import JSONLoader
from langchain.text_splitter import RecursiveCharacterTextSplitter
from langchain_core.documents import Document
# Import logging library for tracking execution and errors
from loguru import logger
# Import library to load environment variables
from dotenv import load_dotenv
# Import datetime for timestamp handling
from datetime import datetime, UTC
# Import tempfile for creating temporary files
import tempfile
# Import psutil for monitoring system resources
import psutil
# Import sys for system-level operations
import sys
# Import time for measuring execution duration
import time

# Verify that the gzip module is available
try:
    import gzip
except ImportError:
    # Log error and exit if gzip is not available
    logger.error("Python's gzip module is not available. Please ensure you're using Python 3.x.")
    sys.exit(1)

# Load environment variables from .env file
load_dotenv()

# Configure logging to write to a file with rotation and retention policies
logger.add("precompute.log", level="INFO", rotation="20 MB", retention="7 days")

# Initialize the HuggingFace embedding model once at startup
try:
    EMBEDDING_MODEL = HuggingFaceEmbeddings(
        model_name="all-MiniLM-L12-v2",  # Specify the embedding model
        model_kwargs={"device": "cpu", "trust_remote_code": True},  # Run on CPU and allow remote code
        encode_kwargs={"batch_size": 8, "normalize_embeddings": True}  # Set batch size and normalize embeddings
    )
    logger.info("Embedding model initialized successfully")
except Exception as e:
    # Log error and exit if embedding model initialization fails
    logger.error(f"Failed to initialize embedding model: {str(e)}")
    sys.exit(1)

def log_memory_usage():
    """Log current memory usage of the process."""
    process = psutil.Process()  # Get the current process
    mem_info = process.memory_info()  # Get memory usage details
    logger.debug(f"Memory usage: {mem_info.rss / 1024**2:.2f} MB")  # Log memory in MB

def log_cpu_usage():
    """Log current CPU usage."""
    cpu_percent = psutil.cpu_percent(interval=1)  # Measure CPU usage over 1 second
    logger.debug(f"CPU usage: {cpu_percent:.2f}%")  # Log CPU percentage

def process_policy_data(policy_data: dict, position_id: str, collection_name: str) -> List[Document]:
    """Convert policy data into document chunks for indexing."""
    try:
        # Extract policy ID and position ID from the data
        md_id = str(policy_data.get("md_id", ""))
        policy_position_id = str(policy_data.get("PositionId", "01")).zfill(2)  # Default to "01" and pad with zero

        # Skip processing if the policy's PositionId doesn't match the target
        if policy_position_id != position_id:
            logger.debug(f"Skipping policy {md_id}: PositionId {policy_position_id} does not match {position_id}")
            return []

        # Serialize policy data to JSON for hashing
        policy_data_str = json.dumps(policy_data, sort_keys=True, default=str)
        policy_hash = hashlib.sha256(policy_data_str.encode()).hexdigest()  # Compute SHA-256 hash

        # Create a temporary JSON file to store policy data
        with tempfile.NamedTemporaryFile(mode='w', suffix='.json', delete=False, encoding='utf-8') as temp_file:
            temp_file.write(policy_data_str)
            temp_file_path = temp_file.name

        # Load JSON data using LangChain's JSONLoader
        loader = JSONLoader(temp_file_path, jq_schema=".", text_content=False)
        documents = loader.load()
        # Split documents into chunks of 400 characters with 80-character overlap
        text_splitter = RecursiveCharacterTextSplitter(chunk_size=400, chunk_overlap=80)
        policy_chunks = text_splitter.split_documents(documents)
        # Add metadata to each chunk
        for doc in policy_chunks:
            doc.metadata.update({
                "PositionId": policy_position_id,
                "md_id": md_id,
                "PolicyType": collection_name.lower(),
                "hash": policy_hash
            })
        # Clean up the temporary file
        os.remove(temp_file_path)
        logger.debug(f"Processed policy {md_id} into {len(policy_chunks)} chunks")
        return policy_chunks
    except Exception as e:
        # Log error and return empty list if processing fails
        logger.error(f"Failed to process policy {md_id}: {str(e)}")
        return []

async def fetch_all_position_ids(db: AsyncClient, cache_file: str = "firestore_cache.pkl") -> Set[str]:
    """Fetch all unique PositionId values from Firestore with caching."""
    try:
        start_time = time.time()
        # Check if cache file exists and is less than 24 hours old
        if os.path.exists(cache_file):
            with open(cache_file, "rb") as f:
                cached_data = pickle.load(f)
                cached_timestamp = datetime.fromisoformat(cached_data["timestamp"])
                if (datetime.now(UTC) - cached_timestamp).total_seconds() < 86400:  # 24-hour cache
                    logger.info("Loaded PositionIds from cache")
                    return cached_data["position_ids"]

        position_ids = set()  # Initialize set to store unique PositionIds
        # Define Firestore collections to query
        collections = ["Vacation", "AccidentalCoverage", "Anti-Drug", "Anti-Harassment", "Appraisal", "Resignation"]

        # Iterate through each collection
        for collection_name in collections:
            collection_ref = db.collection(collection_name)
            # Asynchronously stream documents from the collection
            docs = [doc async for doc in collection_ref.stream()]
            for doc in docs:
                policy_data = doc.to_dict() or {}
                # Extract PositionId, default to "01", and pad with zero
                position_id = str(policy_data.get("PositionId", "01")).zfill(2)
                position_ids.add(position_id)

        duration = time.time() - start_time  # Calculate query duration
        logger.info(f"Fetched {len(position_ids)} unique PositionIds in {duration:.2f} seconds")
        # Warn if query takes too long, suggesting Firestore indexes
        if duration > 5:
            logger.warning(
                "Firestore query took >5 seconds. Add indexes in Firestore console:\n"
                "Collections: Vacation, AccidentalCoverage, Anti-Drug, Anti-Harassment, Appraisal, Resignation\n"
                "Field: PositionId (Ascending)"
            )

        # Save PositionIds to cache file
        with open(cache_file, "wb") as f:
            pickle.dump({"position_ids": position_ids, "timestamp": datetime.now(UTC).isoformat()}, f)
        logger.info(f"Saved PositionIds to cache: {cache_file}")
        return position_ids
    except Exception as e:
        # Log error and return empty set if fetching fails
        logger.error(f"Failed to fetch PositionIds: {str(e)}")
        return set()

async def process_collection(collection_ref, position_id: str, existing_hashes: Set[str], collection_name: str) -> Tuple[List[Document], Set[str]]:
    """Process a Firestore collection asynchronously, skipping unchanged policies."""
    chunks = []  # List to store document chunks
    policy_types = set()  # Set to store policy types

    try:
        # Asynchronously stream documents from the collection
        docs = [doc async for doc in collection_ref.stream()]
        for doc in docs:
            policy_data = doc.to_dict() or {}
            policy_types.add(collection_name.lower())  # Add policy type

            # Serialize policy data and compute hash
            policy_data_str = json.dumps(policy_data, sort_keys=True, default=str)
            policy_hash = hashlib.sha256(policy_data_str.encode()).hexdigest()

            # Skip unchanged policies based on hash
            if policy_hash in existing_hashes:
                logger.debug(f"Skipping unchanged policy {doc.id}")
                continue

            # Assign default PositionId if missing
            if not policy_data.get("PositionId"):
                policy_data["PositionId"] = "01"
                logger.debug(f"Assigned default PositionId '01' to policy {doc.id}")

            # Process policy data into chunks
            doc_chunks = process_policy_data(policy_data, position_id, collection_name)
            chunks.extend(doc_chunks)

        return chunks, policy_types
    except Exception as e:
        # Log error and return empty results if processing fails
        logger.error(f"Failed to process collection {collection_name} for PositionId {position_id}: {str(e)}")
        return [], set()

def load_existing_cache() -> Tuple[Dict[str, Set[str]], Set[str]]:
    """Load existing policy hashes and types from compressed cache."""
    try:
        # Open and load the compressed cache file
        with gzip.open("policy_cache.pkl.gz", "rb") as f:
            cache = pickle.load(f)
        policy_hashes = {}  # Dictionary to store hashes by PositionId
        policy_types = set(cache.get("policy_types", []))  # Set of policy types

        # Extract hashes from cached documents
        for pid, docs in cache.get("policy_chunks", {}).items():
            policy_hashes[pid] = set()
            for doc in docs:
                doc_hash = doc["metadata"].get("hash")
                if doc_hash:
                    policy_hashes[pid].add(doc_hash)
                else:
                    logger.debug(f"Missing hash in cached document for PositionId {pid}")

        logger.info(f"Loaded compressed cache with {len(policy_hashes)} PositionIds and {len(policy_types)} policy types")
        return policy_hashes, policy_types
    except (FileNotFoundError, KeyError, pickle.UnpicklingError, gzip.BadGzipFile) as e:
        # Log warning and return empty results if cache loading fails
        logger.warning(f"No valid cache found: {str(e)}. Starting fresh.")
        return {}, set()

async def process_position_id(position_id: str, db: AsyncClient, existing_hashes: Set[str]) -> Tuple[str, List[Document], Set[str]]:
    """Process policies for a single PositionId."""
    try:
        start_time = time.time()
        all_chunks = []  # List to store all chunks for the PositionId
        all_policy_types = set()  # Set to store all policy types
        # Define collections to process
        collections = ["AccidentalCoverage", "Anti-Drug", "Anti-Harrasment", "Appraisal", "Bonus",
"CarBuying", "ChildDaycare", "CompanyCarProvision", "ConflictOfInterest",
"CrisisLeave", "DataProtection", "EducationalBenefits", "EmployeeRecognitionProgram",
"FamilyMedicalBenefits", "FoodAllowance", "FuelAllowance", "Grievance", "Health",
"LeavePolicy", "Loan", "MedicalPolicy", "MentorshipProgram", "PrivelegedInformation",
"PromotionDemotion", "ProvidentFund", "Resignation", "RetentionBonus",
"RetirementBenefitsforFamily", "RetirementPlan", "Suspension",
"TrainingAndDevelopment", "Transfer", "TransitionSupport", "TravelReimbursement",
"Vacation", "WorkFromHome"]

        # Process each collection
        for collection_name in collections:
            collection_ref = db.collection(collection_name)
            chunks, policy_types = await process_collection(collection_ref, position_id, existing_hashes, collection_name)
            all_chunks.extend(chunks)
            all_policy_types.update(policy_types)

        duration = time.time() - start_time  # Calculate processing duration
        logger.info(f"Processed PositionId {position_id} with {len(all_chunks)} chunks in {duration:.2f} seconds")
        return position_id, all_chunks, all_policy_types
    except Exception as e:
        # Log error and return empty results if processing fails
        logger.error(f"Error processing PositionId {position_id}: {str(e)}")
        return position_id, [], set()

async def fetch_and_process_policies(db: AsyncClient) -> Tuple[Dict[str, List[Document]], Set[str]]:
    """Fetch and process policies sequentially."""
    try:
        start_time = time.time()
        # Fetch all unique PositionIds
        position_ids = await fetch_all_position_ids(db)
        policy_chunks = {}  # Dictionary to store chunks by PositionId
        all_policy_types = set()  # Set to store all policy types

        # Load existing cache to skip unchanged policies
        existing_hashes, existing_policy_types = load_existing_cache()
        all_policy_types.update(existing_policy_types)

        # Process each PositionId
        for pid in position_ids:
            position_id, chunks, policy_types = await process_position_id(pid, db, existing_hashes.get(pid, set()))
            if chunks:
                policy_chunks[position_id] = chunks
            all_policy_types.update(policy_types)
            log_memory_usage()  # Log resource usage
            log_cpu_usage()

        duration = time.time() - start_time  # Calculate total duration
        logger.info(f"Processed {len(position_ids)} PositionIds in {duration:.2f} seconds")
        return policy_chunks, all_policy_types
    except Exception as e:
        # Log error and raise exception if processing fails
        logger.error(f"Failed to fetch policies: {str(e)}")
        raise

def build_faiss_indices(policy_chunks: Dict[str, List[Document]]) -> None:
    """Build FAISS indices sequentially to avoid contention."""
    start_time = time.time()
    # Process each PositionId in sorted order
    for position_id, chunks in sorted(policy_chunks.items()):
        build_faiss_index(position_id, chunks)
    duration = time.time() - start_time
    logger.info(f"Built FAISS indices in {duration:.2f} seconds")

def build_faiss_index(position_id: str, chunks: List[Document]) -> None:
    """Build FAISS index for a PositionId."""
    try:
        start_time = time.time()
        # Skip if no chunks are available
        if not chunks:
            logger.warning(f"No chunks for PositionId {position_id}, skipping index creation")
            return
        # Create FAISS vector store from chunks using the embedding model
        vectorstore = FAISS.from_documents(chunks, EMBEDDING_MODEL)
        index_path = f"faiss_index_policy_{position_id}"  # Define index save path
        vectorstore.save_local(index_path)  # Save index to disk
        duration = time.time() - start_time
        logger.info(f"Saved FAISS index to {index_path} in {duration:.2f} seconds")
        log_memory_usage()  # Log resource usage
        log_cpu_usage()
    except Exception as e:
        # Log error and raise exception if index creation fails
        logger.error(f"Failed to build FAISS index for PositionId {position_id}: {str(e)}")
        raise

def save_policy_cache(policy_chunks: Dict[str, List[Document]], policy_types: Set[str]) -> None:
    """Save policy chunks and types to compressed cache."""
    try:
        start_time = time.time()
        # Prepare cache data structure
        cache = {
            "policy_chunks": {pid: [doc.__dict__ for doc in chunks] for pid, chunks in policy_chunks.items()},
            "policy_types": list(policy_types),
            "timestamp": datetime.now(UTC).isoformat(),
            "version": "1.0"
        }
        # Save cache to a temporary compressed file
        with gzip.open("temp_policy_cache.pkl.gz", "wb") as f:
            pickle.dump(cache, f)
        # Replace the old cache file with the new one
        os.replace("temp_policy_cache.pkl.gz", "policy_cache.pkl.gz")
        duration = time.time() - start_time
        logger.info(f"Saved compressed policy cache to policy_cache.pkl.gz in {duration:.2f} seconds")
    except Exception as e:
        # Log error if cache saving fails
        logger.error(f"Failed to save policy cache: {str(e)}")

async def main():
    """Main function to precompute policy chunks and FAISS indices."""
    start_time = time.time()
    logger.info("Starting precomputation")
    # Initialize Firestore async client with project ID from environment
    db = AsyncClient(project=os.getenv("GOOGLE_CLOUD_PROJECT", "policy-b021b"))
    try:
        # Fetch and process policies
        policy_chunks, policy_types = await fetch_and_process_policies(db)
        if not policy_chunks:
            logger.error("No policies processed, exiting")
            return
        # Build FAISS indices
        build_faiss_indices(policy_chunks)
        # Save processed data to cache
        save_policy_cache(policy_chunks, policy_types)
        logger.info("Precomputation completed successfully")
    except Exception as e:
        # Log error and raise exception if execution fails
        logger.error(f"Main execution failed: {str(e)}")
        raise
    finally:
        logger.info("Firestore client closed")
        duration = time.time() - start_time
        logger.info(f"Total runtime: {duration:.2f} seconds")

# Entry point of the script
if __name__ == "__main__":
    # Run the main async function
    asyncio.run(main())