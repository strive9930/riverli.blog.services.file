# RiverLi Blog File 服务

唯一上传入口（2026-12-27 媒体归属决策）：图片 `POST /api/file/file/upload-image`、
通用文件 `POST /api/file/file/upload`，含扩展名+MIME 白名单、桶/路径穿越校验、所有者校验。
blog 服务 Media 接口已弃用，禁止双写；业务只存本服务返回的 URL。

## 数据库迁移

- EF 迁移在 `riverli.blog.services.file.Infrastructure/Migrations/`，初始迁移
  `20261227020000_InitialFileSchema` 与部署 SQL `02-file-schema.sql` 对齐
  （FileDirectories/FileTags/FileItems/FileItemTags），Up 为幂等建表，
  兼容现网已建表无迁移历史的库。
- 启动时 `DbSeeder` 执行 `MigrateAsync`；部署前先备份并在非生产库验证，禁止生产执行 Down。
- 后续结构变更用 `dotnet ef migrations add` 常规生成，不要手写 DDL。

## 文档与健康检查

OpenAPI/Scalar 仅 Development（`/openapi/v1.json`、`/scalar/v1`）；
`GET /health` 综合、`GET /health/ready` 就绪、`GET /health/live` 存活（共享库提供）。
