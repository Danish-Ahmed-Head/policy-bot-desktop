"""
Policy Document Processor

This module processes various policy JSON files into structured LangChain Documents.
It includes specialized processors for different policy types and a fallback processor.
"""

from langchain.docstore.document import Document
from typing import Dict, List, Callable
import json
import os
from pathlib import Path

# ----------------------------
# 1. PROCESSOR REGISTRY (compatible with all Python 3.x versions)
# ----------------------------
PROCESSOR_REGISTRY = {}  # type: Dict[str, Callable[[str], List[Document]]]

def register_processor(file_pattern: str):
    """Decorator to register processors for specific file patterns"""
    def decorator(func: Callable[[str], List[Document]]):
        PROCESSOR_REGISTRY[file_pattern.lower()] = func
        return func
    return decorator

# ----------------------------
# 2. UTILITY FUNCTIONS
# ----------------------------
def format_reporting_steps(procedure_text: str) -> str:
    """Formats the reporting steps with proper indentation"""
    steps = []
    for line in procedure_text.split('Step '):
        if line.strip():
            step_num = line.split(':')[0]
            step_content = ':'.join(line.split(':')[1:]).strip()
            steps.append(f"{step_num}: {step_content}")
    return '\n'.join([f"  {step}" for step in steps if step])

def format_performance_metrics(metrics_text: str) -> str:
    """Formats the performance metrics with bullet points"""
    sentences = [s.strip() for s in metrics_text.split('.') if s.strip()]
    return '\n'.join([f"- {sentence}." for sentence in sentences])

# ----------------------------
# 3. CUSTOM PROCESSORS
# ----------------------------
@register_processor("antiharassment.json")
def process_anti_harassment(file_path: str) -> List[Document]:
    """Process Anti-Harassment.json into structured documents"""
    with open(file_path) as f:
        data = json.load(f)
    
    documents = []
    for item in data:
        # Format definition with bullet points
        definition = item['DefinitionOfHarassment'].replace('. ', '.\n- ')
        
        # Create content using string concatenation instead of multi-line f-string
        content = (
            f"Anti-Harassment Policy for {item['Role']} ({item['ExperienceRange']})\n\n"
            f"Purpose: {item['Purpose']}\n"
            f"Scope: {item['Scope']}\n\n"
            f"Key Definitions:\n- {definition}\n\n"
            f"Reporting Procedures:\n{format_reporting_steps(item['ReportingProcedures'])}\n\n"
            f"Disciplinary Actions: {item['DisciplinaryActions']}"
        )
        
        documents.append(Document(
            page_content=content,
            metadata={
                "policy_type": "anti_harassment",
                "policy_id": item["PolicyId"],
                "role": item["Role"],
                "experience": item["ExperienceRange"],
                "applies_to": item["Scope"].split(':')[1].strip() if ':' in item["Scope"] else item["Scope"]
            }
        ))
    return documents
# ----------------------------
# 4. CORE PROCESSING FUNCTIONS
# ----------------------------
def process_policy_file(file_path: str) -> List[Document]:
    """Main processing router"""
    filename = Path(file_path).name.lower()
    
    for pattern, processor in PROCESSOR_REGISTRY.items():
        if pattern in filename:
            return processor(file_path)
    
    return process_general_json(file_path)

def process_general_json(file_path: str) -> List[Document]:
    """Fallback processor for unrecognized files"""
    try:
        with open(file_path) as f:
            data = json.load(f)
    except (json.JSONDecodeError, IOError) as e:
        raise ValueError(f"Failed to parse {file_path}: {str(e)}")
    
    return [Document(
        page_content=json.dumps(item, indent=2),
        metadata={"source_file": Path(file_path).name}
    ) for item in data]

def process_all_policies(folder_path: str) -> List[Document]:
    """Process all JSON files in a directory"""
    all_docs = []
    for file_path in Path(folder_path).glob("*.json"):
        try:
            docs = process_policy_file(str(file_path))
            all_docs.extend(docs)
            print(f"✅ Processed {len(docs)} docs from {file_path.name}")
        except Exception as e:
            print(f"⚠️ Failed to process {file_path.name}: {str(e)}")
    return all_docs


if __name__ == "__main__":
    # Test the processors
    print("\nTesting Anti-Harassment Policy Processor:")
    anti_harassment_docs = process_anti_harassment("Policy\\Anti-Harrasment.json")
    for i, doc in enumerate(anti_harassment_docs[:]):  # Just show first doc
        print(f"\nDocument {i+1}:")
        print("--- Content ---")
        print(doc.page_content)
        print("--- Metadata ---")
        print(doc.metadata)
    
    
    print("\nTesting Directory Processing:")
    all_docs = process_all_policies("your_policies_directory/")
    print(f"\nTotal documents processed: {len(all_docs)}")