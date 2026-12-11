# QGo ML wait-time sidecar + retraining job (same image)
FROM python:3.11-slim-bookworm
ENV PYTHONUNBUFFERED=1 ACCEPT_EULA=Y DEBIAN_FRONTEND=noninteractive
# Microsoft ODBC Driver 18 (train_wait_model.py --connection-string uses pyodbc)
RUN apt-get update && apt-get install -y --no-install-recommends curl gnupg ca-certificates unixodbc \
 && curl -fsSL https://packages.microsoft.com/keys/microsoft.asc | gpg --dearmor -o /usr/share/keyrings/microsoft-prod.gpg \
 && echo "deb [arch=amd64 signed-by=/usr/share/keyrings/microsoft-prod.gpg] https://packages.microsoft.com/debian/12/prod bookworm main" > /etc/apt/sources.list.d/mssql-release.list \
 && apt-get update && apt-get install -y --no-install-recommends msodbcsql18 \
 && rm -rf /var/lib/apt/lists/*
WORKDIR /app
# Versions pinned to the ones wait_model.joblib was trained with (sklearn pickles are version-sensitive).
RUN pip install --no-cache-dir "scikit-learn==1.6.1" "pandas==2.3.3" "numpy==2.0.2" "joblib==1.5.3" "pyodbc>=5.0.0"
COPY ml/serve_wait_model.py ml/train_wait_model.py ml/wait_model.joblib /app/
COPY ml/external_datasets/ /app/external_datasets/
COPY deploy/ml/entrypoint.sh deploy/ml/retrain.py /app/
RUN chmod +x /app/entrypoint.sh
EXPOSE 5099
HEALTHCHECK --interval=30s --timeout=5s --start-period=30s CMD python -c "import urllib.request,json,sys; sys.exit(0 if json.load(urllib.request.urlopen('http://127.0.0.1:5099/health'))['ok'] else 1)"
ENTRYPOINT ["/app/entrypoint.sh"]
CMD ["serve"]
