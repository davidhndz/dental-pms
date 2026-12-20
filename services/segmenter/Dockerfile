# Demo branch only: CPU tooth segmentation with iMeshSegNet. See README.md in this folder.
FROM python:3.12-slim
WORKDIR /app
# CPU-only PyTorch (the CUDA build is several GB larger), then the rest from PyPI.
RUN pip install --no-cache-dir torch==2.5.1 --index-url https://download.pytorch.org/whl/cpu
COPY requirements.txt .
RUN pip install --no-cache-dir -r requirements.txt
# The checkpoint is fetched at build time from the authors' repository (pinned commit), never stored in this repo:
# it was trained on Teeth3DS, which is licensed for non-commercial use.
ADD --chmod=644 --checksum=sha256:b1d7bd06b2fa4acf8fb9ae8df361026f4c3d6414a951923d2186b2061e13f1f0 https://github.com/Tai-Hsien/MeshSegNet/raw/826ce916fe0f926243a4445add9d2edad1ed70a3/checkpoints/iMeshSegNet_17_classes_teeth3ds.tar /model/iMeshSegNet_17_classes_teeth3ds.tar
# The official Teeth3DS test lists, so the service can say whether a scan was held out from the model's training.
ADD --chmod=644 https://raw.githubusercontent.com/abenhamadou/3DTeethSeg_MICCAI_Challenges/6220bfa6c26a1f24ab5f19ee1bc918e10a5d425e/dataset/Teeth3DS_split/testing_upper.txt /model/split/testing_upper.txt
ADD --chmod=644 https://raw.githubusercontent.com/abenhamadou/3DTeethSeg_MICCAI_Challenges/6220bfa6c26a1f24ab5f19ee1bc918e10a5d425e/dataset/Teeth3DS_split/testing_lower.txt /model/split/testing_lower.txt
COPY imeshsegnet.py app.py ./
RUN chmod -R a+rX /model && useradd --system --uid 10001 segmenter
USER segmenter
EXPOSE 8000
CMD ["uvicorn", "app:app", "--host", "0.0.0.0", "--port", "8000", "--workers", "1"]
