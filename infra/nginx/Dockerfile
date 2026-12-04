FROM nginxinc/nginx-unprivileged:1.27-alpine
USER root
RUN apk add --no-cache curl
USER 101
ENV NGINX_RESOLVER=127.0.0.11
ENV USER_SVC_URL=http://user-management-service:8080
ENV ADMIN_SVC_URL=http://admin-management-service:8080
ENV NOTIF_SVC_URL=http://notification-service:8080
ENV VERIFY_SVC_URL=http://verification-service:8080
ENV BALANCE_SVC_URL=http://balance-service:8080
ENV CHAT_SVC_URL=http://chat-service:8080
ENV CHESS_SVC_URL=http://chess-room-service:8080
ENV FRIENDS_SVC_URL=http://friendship-service:8080

COPY nginx.conf.template /etc/nginx/nginx.conf.template
EXPOSE 8080
HEALTHCHECK --interval=10s --timeout=5s --retries=5 CMD curl -fsS http://127.0.0.1:8080/health || exit 1
CMD ["/bin/sh", "-c", "envsubst '${NGINX_RESOLVER} ${USER_SVC_URL} ${ADMIN_SVC_URL} ${NOTIF_SVC_URL} ${VERIFY_SVC_URL} ${BALANCE_SVC_URL} ${CHAT_SVC_URL} ${CHESS_SVC_URL} ${FRIENDS_SVC_URL}' < /etc/nginx/nginx.conf.template > /tmp/nginx.conf && exec nginx -c /tmp/nginx.conf -g 'daemon off;'"]
