from huggingface_hub import hf_hub_download, list_repo_files, repo_info
import os
from dotenv import load_dotenv


load_dotenv()

def get_available_files(repo_id, token):
    try:
        return list_repo_files(repo_id=repo_id, token=token)
    except Exception as e:
        print(f"⚠️ Couldn't list repo files: {str(e)}")
        return None

def select_best_model(available_files):
    preferred_quants = [
        "Phi-3-mini-4k-instruct.Q4_K_M.gguf",
        "Phi-3-mini-4k-instruct-v0.3-Q4_K_M.gguf",
        "Phi-3-mini-4k-instruct.Q5_K_M.gguf",
        "Phi-3-mini-4k-instruct-v0.3-Q5_K_M.gguf",
        "Phi-3-mini-4k-instruct.IQ3_M.gguf",
        "Phi-3-mini-4k-instruct.IQ2_M.gguf"
    ]
    for quant in preferred_quants:
        if quant in available_files:
            return quant
    return None

def download_phi3_model():
    if not os.getenv("HF_TOKEN"):
        print("❌ HF_TOKEN not set in .env file. Please add your Hugging Face token.")
        return None

    repo_id = os.getenv("MODEL_REPO", "bartowski/Phi-3-mini-4k-instruct-GGUF")
    filename = os.getenv("MODEL_FILE", "Phi-3-mini-4k-instruct.Q4_K_M.gguf")
    model_path = os.getenv("MODEL_PATH", os.path.join("models", filename))

    os.makedirs("models", exist_ok=True)

    if os.path.exists(model_path):
        print(f"✅ Model already exists at: {model_path}")
        return model_path

    print(f"🔍 Checking repository: {repo_id}")
    try:
        repo_info(repo_id=repo_id, token=os.getenv("HF_TOKEN"))
    except Exception as e:
        print(f"❌ Repository {repo_id} not accessible: {str(e)}")
        print("Please verify MODEL_REPO in .env or try 'microsoft/Phi-3-mini-4k-instruct-gguf'.")
        return None

    available_files = get_available_files(repo_id, os.getenv("HF_TOKEN"))
    if available_files is None:
        print("❌ Unable to fetch available files. Check your HF_TOKEN and network connection.")
        return None

    if filename not in available_files:
        print(f"⚠️ File '{filename}' not found in repository {repo_id}.")
        selected_file = select_best_model(available_files)
        if selected_file:
            print(f"✅ Found alternative: {selected_file}")
            filename = selected_file
            model_path = os.path.join("models", filename)
        else:
            print("❌ No suitable model files found.")
            print("Available files (up to 10):")
            for f in available_files[:10]:
                print(f"- {f}")
            print("Please update MODEL_FILE in .env to match an available file.")
            return None

    print(f"⬇️ Downloading {filename}...")
    try:
        downloaded_path = hf_hub_download(
            repo_id=repo_id,
            filename=filename,
            local_dir="models",
            local_dir_use_symlinks=False,
            resume_download=True,
            token=os.getenv("HF_TOKEN")
        )
        print(f"✅ Success! Model saved to: {downloaded_path}")
        if not os.path.exists(downloaded_path):
            print(f"❌ Downloaded file not found at {downloaded_path}. Download may have failed.")
            return None
        return downloaded_path
    except Exception as e:
        print(f"❌ Download failed: {str(e)}")
        print("Please check your network, HF_TOKEN, or repository details.")
        return None

if __name__ == "__main__":
    model_path = download_phi3_model()
    if model_path:
        print(f"🚀 Model ready at: {model_path}")
    else:
        print("😞 Model download failed.")