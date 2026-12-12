FROM node:24-alpine AS build
WORKDIR /app
COPY package.json package-lock.json ./
RUN npm ci
COPY . .
RUN npm run build

# VAPT N-4 / N-2 / CVEs: official nginx stable (patched fastest), run as the
# unprivileged nginx user (uid 101) on port 8080, Alpine packages upgraded at build.
FROM nginx:1.30-alpine
RUN apk upgrade --no-cache && rm -f /etc/nginx/conf.d/*.conf
COPY nginx-main.conf /etc/nginx/nginx.conf
COPY nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /app/dist/engro-ppe/browser /usr/share/nginx/html
USER 101
EXPOSE 8080
HEALTHCHECK --interval=20s --timeout=5s --retries=8 CMD wget -qO- http://127.0.0.1:8080/ || exit 1
# Skip the image's entrypoint scripts: they edit config files and expect root.
ENTRYPOINT []
CMD ["nginx", "-g", "daemon off;"]
