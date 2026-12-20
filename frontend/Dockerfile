# syntax=docker/dockerfile:1
# EventFlow web app + gateway. Build context: frontend/.
#
# Serves the built single-page app AND forwards /api/ and /hubs/ to the API, so the browser sees ONE origin: the refresh cookie
# stays first-party (SameSite=Strict works) and no CORS is needed. See docs/DEPLOYMENT.md and ADR 0013. A host that serves the
# static files itself can use `npm run build` and the generated dist/_headers instead (cross-site cookies: see the ADR).
#
#   docker build -t eventflow-web --build-arg VITE_API_BASE_URL=https://app.example.org .
#   docker run -p 8080:8080 -e API_UPSTREAM=http://eventflow-api:10000 eventflow-web
#
# VITE_API_BASE_URL is the PUBLIC URL the browser uses for the API. Behind this gateway that is the web app's own public URL.

FROM node:24-alpine AS build
WORKDIR /app
COPY package.json package-lock.json ./
RUN npm ci --ignore-scripts
COPY . .
ARG VITE_API_BASE_URL
ENV VITE_API_BASE_URL=${VITE_API_BASE_URL} \
    EVENTFLOW_REQUIRE_HTTPS_API=1
# `tsc -b && vite build`; fails when VITE_API_BASE_URL is not an https URL (see vite.config.ts), so a localhost build never ships.
RUN npm run build

FROM nginxinc/nginx-unprivileged:1.28-alpine AS runtime
# nginx-unprivileged runs as uid 101 and listens on 8080. Templates in /etc/nginx/templates are rendered with envsubst at start.
COPY deploy/nginx.conf.template /etc/nginx/templates/default.conf.template
COPY --from=build /app/dist /usr/share/nginx/html
ENV NGINX_ENTRYPOINT_LOCAL_RESOLVERS=1 \
    NGINX_ENVSUBST_FILTER=API_UPSTREAM|NGINX_LOCAL_RESOLVERS|PORT \
    API_UPSTREAM=http://eventflow-api:10000 \
    PORT=8080
EXPOSE 8080
HEALTHCHECK --interval=30s --timeout=3s --start-period=5s --retries=3 CMD wget -q -O /dev/null "http://127.0.0.1:${PORT}/healthz"
