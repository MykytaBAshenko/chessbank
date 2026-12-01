.PHONY: up down reset logs ps test verify

up:
	docker compose up -d --build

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
