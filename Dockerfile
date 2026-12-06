FROM node:22-alpine AS frontend-builder
WORKDIR /app/frontend
COPY frontend/package*.json ./
RUN npm ci
COPY frontend/ ./
RUN npm run build

FROM python:3.12-slim
WORKDIR /app
ENV PYTHONUNBUFFERED=1 \
    HOST=0.0.0.0 \
    PORT=3090 \
    DATA_DIR=/app/data \
    STATIC_DIR=/app/frontend/dist

COPY server/ /app/server/
COPY --from=frontend-builder /app/frontend/dist /app/frontend/dist
RUN mkdir -p /app/data
EXPOSE 3090
CMD ["python3", "-m", "server.app"]
