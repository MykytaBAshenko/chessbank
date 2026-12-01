# Ansible Automation

- `local-deploy.yml`: Builds and starts the complete local Docker Compose stack and waits for health endpoints.

Run locally:
```bash
ansible-playbook infra/ansible/local-deploy.yml
```

Future playbooks for Azure `dev` and `prod` environments will live in this directory.
