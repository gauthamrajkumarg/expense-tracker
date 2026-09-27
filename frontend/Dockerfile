FROM node:24.21.0-alpine3.24 AS build
WORKDIR /src/frontend
COPY frontend/package.json frontend/package-lock.json ./
RUN npm install --global npm@11.20.0 && npm ci
COPY frontend/ ./
RUN npm run build

FROM node:24.21.0-alpine3.24 AS runtime
WORKDIR /app
ENV NODE_ENV=production \
    PORT=3000 \
    HOSTNAME=0.0.0.0 \
    NEXT_TELEMETRY_DISABLED=1 \
    HOME=/tmp \
    TMPDIR=/tmp
COPY --from=build --chown=node:node /src/frontend/.next/standalone/ ./
COPY --from=build --chown=node:node /src/frontend/.next/static/ ./.next/static/
COPY --from=build --chown=node:node /src/frontend/public/ ./public/
RUN mkdir -p /app/.next/cache && chown -R node:node /app/.next/cache
USER node
EXPOSE 3000
STOPSIGNAL SIGTERM
HEALTHCHECK --interval=10s --timeout=3s --start-period=20s --retries=5 \
    CMD node -e "fetch('http://127.0.0.1:3000/').then(r => process.exit(r.ok ? 0 : 1)).catch(() => process.exit(1))"
CMD ["node", "standalone-bootstrap.mjs"]
