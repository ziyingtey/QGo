# Staff/manager web (static) served by Caddy, which also reverse-proxies /api and /hubs to the API
FROM node:22-alpine AS build
WORKDIR /web
COPY apps/staff-web/package.json apps/staff-web/package-lock.json ./
RUN npm ci
COPY apps/staff-web/ ./
ARG VITE_API_URL
ENV VITE_API_URL=${VITE_API_URL}
RUN npx vite build

FROM caddy:2-alpine
COPY deploy/Caddyfile /etc/caddy/Caddyfile
COPY --from=build /web/dist /srv/staff
