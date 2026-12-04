FROM node:22-alpine AS deps
WORKDIR /app
COPY package.json ./
RUN npm install --no-audit --no-fund

FROM deps AS build
COPY . .
RUN npm run build

FROM nginxinc/nginx-unprivileged:1.27-alpine AS runtime
USER root
RUN apk add --no-cache curl
ENV GATEWAY_UPSTREAM=http://gateway:8080
ENV NGINX_RESOLVER=127.0.0.11
COPY default.conf.template /etc/nginx/templates/default.conf.template
COPY --from=build /app/dist/admin-app/browser /usr/share/nginx/html
EXPOSE 8080
USER 101
HEALTHCHECK --interval=10s --timeout=5s --retries=5 CMD curl -fsS http://127.0.0.1:8080 || exit 1
CMD ["nginx", "-g", "daemon off;"]
