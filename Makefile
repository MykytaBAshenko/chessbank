.PHONY: up down reset logs ps test verify dev-bank dev-admin dev-frontend prod-frontend monitoring-up monitoring-down sonarqube-up sonarqube-down sonarqube-scan security-scan aws-ai-test aws-ai-deploy aws-ai-destroy azure-dev-deploy azure-dev-destroy azure-prod-deploy azure-prod-destroy k8s-local-up k8s-local-down k8s-local-status k8s-dev-deploy k8s-dev-destroy k8s-prod-deploy k8s-prod-destroy

up:
	docker compose up -d --build

dev-bank:
	docker compose up -d --build --no-deps admin-app
	docker compose -f docker-compose.yml -f docker-compose.dev.yml up -d --build --no-deps bank-app

dev-admin:
	docker compose up -d --build --no-deps bank-app
	docker compose -f docker-compose.yml -f docker-compose.dev.yml up -d --build --no-deps admin-app

dev-frontend:
	docker compose -f docker-compose.yml -f docker-compose.dev.yml up -d --build --no-deps bank-app admin-app

prod-frontend:
	docker compose up -d --build --no-deps bank-app admin-app

down:
	docker compose down

reset:
	docker compose down -v

ps:
	docker compose ps

logs:
	docker compose logs -f --tail=100

test:
	docker run --rm -v "$(CURDIR):/src" -w /src/services mcr.microsoft.com/dotnet/sdk:8.0 dotnet test ChessBank.sln --configuration Release

verify:
	python3 scripts/verify-local.py

aws-ai-test:
	python3 -m unittest discover -s services/AwsAiVerifyService/tests -v

aws-ai-deploy:
	ansible-playbook infra/ansible/deploy-aws-ai-verify.yml

aws-ai-destroy:
	ansible-playbook infra/ansible/deploy-aws-ai-verify.yml -e tf_action=destroy

monitoring-up:
	docker compose -f docker-compose.yml -f docker-compose.monitoring.yml up -d --build

monitoring-down:
	docker compose -f docker-compose.yml -f docker-compose.monitoring.yml down

sonarqube-up:
	docker compose -f docker-compose.yml -f docker-compose.monitoring.yml -f docker-compose.security.yml up -d sonarqube
	@echo "Waiting for SonarQube to report UP and ensuring default credentials (admin / password)..."
	@for i in $$(seq 1 36); do \
		if curl -fsS http://localhost:9000/api/system/status 2>/dev/null | grep -q '"status":"UP"'; then \
			curl -sS -u admin:admin -X POST http://localhost:9000/api/users/change_password -d "login=admin&previousPassword=admin&password=password" >/dev/null 2>&1 || true; \
			curl -sS -u admin:password -X POST http://localhost:9000/api/settings/set -d "key=sonar.forceAuthentication&value=false" >/dev/null 2>&1 || true; \
			echo "SonarQube ready at http://localhost:9000 (admin / password)"; \
			break; \
		fi; \
		sleep 5; \
	done

sonarqube-down:
	docker compose -f docker-compose.yml -f docker-compose.monitoring.yml -f docker-compose.security.yml stop sonarqube

sonarqube-scan:
	docker run --rm --network chessbank_chessbank-net -v "$(CURDIR):/usr/src" -e SONAR_HOST_URL="http://sonarqube:9000" -e SONAR_TOKEN="$(SONAR_TOKEN)" sonarsource/sonar-scanner-cli:latest

security-scan:
	curl -fsS -X POST http://localhost:9105/scan | python3 -m json.tool

azure-dev-deploy:
	set -a && [ -f .env ] && . ./.env; set +a && ansible-playbook infra/ansible/deploy-azure.yml -e "env=dev"

azure-dev-destroy:
	set -a && [ -f .env ] && . ./.env; set +a && ansible-playbook infra/ansible/deploy-azure.yml -e "env=dev tf_action=destroy"

azure-prod-deploy:
	set -a && [ -f .env ] && . ./.env; set +a && unset ARM_CLIENT_ID ARM_CLIENT_SECRET ARM_TENANT_ID && export ARM_SUBSCRIPTION_ID="$${ARM_SUBSCRIPTION_ID:-$$(az account show --query id -o tsv)}" && ansible-playbook infra/ansible/deploy-azure.yml -e "env=prod"

azure-prod-destroy:
	set -a && [ -f .env ] && . ./.env; set +a && unset ARM_CLIENT_ID ARM_CLIENT_SECRET ARM_TENANT_ID && export ARM_SUBSCRIPTION_ID="$${ARM_SUBSCRIPTION_ID:-$$(az account show --query id -o tsv)}" && ansible-playbook infra/ansible/deploy-azure.yml -e "env=prod tf_action=destroy"

k8s-local-up:
	ansible-playbook infra/ansible/deploy-k8s.yml -e "env=k8s_local k8s_action=deploy"

k8s-local-down:
	ansible-playbook infra/ansible/deploy-k8s.yml -e "env=k8s_local k8s_action=destroy"

k8s-local-status:
	kubectl --context docker-desktop get deployments,pods,hpa,svc,ingress -n chessbank

k8s-dev-deploy:
	set -a && [ -f .env ] && . ./.env; set +a && ansible-playbook infra/ansible/deploy-k8s.yml -e "env=dev_aks k8s_action=deploy"

k8s-dev-destroy:
	set -a && [ -f .env ] && . ./.env; set +a && ansible-playbook infra/ansible/deploy-k8s.yml -e "env=dev_aks k8s_action=destroy"

k8s-prod-deploy:
	set -a && [ -f .env ] && . ./.env; set +a && unset ARM_CLIENT_ID ARM_CLIENT_SECRET ARM_TENANT_ID && export ARM_SUBSCRIPTION_ID="$${ARM_SUBSCRIPTION_ID:-$$(az account show --query id -o tsv)}" && ansible-playbook infra/ansible/deploy-k8s.yml -e "env=prod_aks k8s_action=deploy"

k8s-prod-destroy:
	set -a && [ -f .env ] && . ./.env; set +a && unset ARM_CLIENT_ID ARM_CLIENT_SECRET ARM_TENANT_ID && export ARM_SUBSCRIPTION_ID="$${ARM_SUBSCRIPTION_ID:-$$(az account show --query id -o tsv)}" && ansible-playbook infra/ansible/deploy-k8s.yml -e "env=prod_aks k8s_action=destroy"
