# Regras do Workspace — Finis

## Publicação Local no Docker Após Alterações

- Sempre que realizar ajustes de código no backend (`backend/`) ou no frontend (`frontend/`), **reconstrua e atualize os containers Docker locais** ao final das edições para que o usuário possa testar imediatamente:
  - Execute `docker compose up -d --build` na raiz do repositório (`finis_backend` na porta `5000` e `finis_frontend` na porta `4201`).
  - No Windows, caso o acesso ao daemon/configuração do Docker (`npipe:////./pipe/docker_engine` ou `.docker/config.json`) seja negado no sandbox, repita o comando com `BypassSandbox: true` mantendo o mesmo `toolSummary`.
- Após `docker compose up -d --build`, valide o status com `docker ps --filter "name=finis_"` e verifique os logs recentes de inicialização (`docker logs finis_backend --tail 20`) para confirmar que a API iniciou sem erros e que eventuais atualizações de schema no MySQL foram aplicadas.
- Para compilações rápidas do backend no sandbox antes do Docker, utilize `dotnet build backend/Finis.Api/Finis.Api.csproj --no-restore` quando a restauração NuGet estiver bloqueada por acesso ao `NuGet.Config` do usuário.
