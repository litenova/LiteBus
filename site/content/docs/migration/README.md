# Migration Guides

Migration guides list the breaking changes and upgrade steps for each LiteBus major version. Start with the guide for the version you run today, then apply each guide in release sequence until you reach 8.4.0. Each guide assumes the previous major version is already applied.

## Guides

- [Migrating to v8](v8.md) -- Upgrade from v7 to v8, including the 8.3.0 to 8.4.0 changes at the top of the guide.
- [Migrating to v7](v7.md) -- Upgrade from v6 to v7, including the 7.0.0 to 7.1.0 Entity Framework Core change.
- Earlier upgrades live in the repository archive: [v6](https://github.com/litenova/LiteBus/blob/main/docs/archive/migration/v6.md), [v5](https://github.com/litenova/LiteBus/blob/main/docs/archive/migration/v5.md), and [v4](https://github.com/litenova/LiteBus/blob/main/docs/archive/migration/v4.md).
- Coming from MediatR: [Migrating from MediatR](../getting-started/from-mediatr.md) maps MediatR handlers to LiteBus mediators.

## Upgrading Across More Than One Major Version

Apply the guides in release order, oldest first. An application on v5 moving to 8.4.0 applies the v6 guide, then v7, then v8. Do not skip an intermediate guide, because each later guide assumes the package names and pipeline vocabulary from the earlier releases.

Most breaks surface at compile time or at composition. Fix the reported identifier, registration, or schema step, rebuild, and run your protocol, HTTP, persistence, and durable-messaging tests before you deploy.

## Next

- [Migrating to v8](v8.md) -- Upgrade a v7 application to 8.4.0.
- [Migrating to v7](v7.md) -- Upgrade a v6 application to v7.
- [Migrating from MediatR](../getting-started/from-mediatr.md) -- Move a MediatR application to LiteBus.
