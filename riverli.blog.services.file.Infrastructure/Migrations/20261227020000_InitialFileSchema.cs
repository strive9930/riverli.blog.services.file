using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace riverli.blog.services.file.Infrastructure.Migrations
{
    /// <summary>
    /// File 服务初始迁移（2026-12-27 补齐，此前无 Migrations、靠部署 SQL 建表）。
    /// 表结构与现有 02-file-schema.sql 及 FileDbContext 配置逐项对齐：
    /// FileDirectories / FileTags / FileItems / FileItemTags（多对多连接表）。
    ///
    /// 为什么 Up 用 CREATE TABLE IF NOT EXISTS 而非 CreateTable：
    /// 现网库已由 02-file-schema.sql 建表且无迁移历史记录，DbSeeder 启动时
    /// MigrateAsync 会执行本迁移——幂等 DDL 使其在现网安全落历史记录、不重复建表，
    /// 在全新空库则正常建表。后续结构变更请用常规 EF 迁移，不要再手写 DDL。
    /// 本文件只写不执行：部署前先备份，并在非生产库验证 MigrateAsync。
    /// </summary>
    public partial class InitialFileSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE TABLE IF NOT EXISTS FileDirectories (
                 Id char(36) CHARACTER SET ascii COLLATE ascii_general_ci NOT NULL,
                 Name varchar(128) NOT NULL,
                 ParentId char(36) CHARACTER SET ascii COLLATE ascii_general_ci NULL,
                 Path varchar(1024) NOT NULL,
                 SortOrder int NOT NULL,
                 Description varchar(256) NULL,
                 CreateTime datetime(6) NOT NULL,
                 Creator varchar(64) NULL,
                 UpdateTime datetime(6) NULL,
                 Updator varchar(64) NULL,
                 IsDeleted tinyint(1) NOT NULL DEFAULT 0,
                 DeleteTime datetime(6) NULL,
                 RowVersion timestamp(6) NULL DEFAULT CURRENT_TIMESTAMP(6) ON UPDATE CURRENT_TIMESTAMP(6),
                 PRIMARY KEY (Id),
                 KEY IX_FileDirectories_ParentId (ParentId),
                 KEY IX_FileDirectories_Path (Path(768)),
                 CONSTRAINT FK_FileDirectories_FileDirectories_ParentId FOREIGN KEY (ParentId) REFERENCES FileDirectories(Id) ON DELETE RESTRICT
                ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;
                """);

            migrationBuilder.Sql("""
                CREATE TABLE IF NOT EXISTS FileTags (
                 Id char(36) CHARACTER SET ascii COLLATE ascii_general_ci NOT NULL,
                 Name varchar(64) NOT NULL,
                 Color varchar(16) NOT NULL,
                 CreateTime datetime(6) NOT NULL,
                 Creator longtext NULL,
                 UpdateTime datetime(6) NULL,
                 Updator longtext NULL,
                 IsDeleted tinyint(1) NOT NULL DEFAULT 0,
                 DeleteTime datetime(6) NULL,
                 RowVersion timestamp(6) NULL DEFAULT CURRENT_TIMESTAMP(6) ON UPDATE CURRENT_TIMESTAMP(6),
                 PRIMARY KEY (Id),
                 UNIQUE KEY IX_FileTags_Name (Name)
                ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;
                """);

            migrationBuilder.Sql("""
                CREATE TABLE IF NOT EXISTS FileItems (
                 Id char(36) CHARACTER SET ascii COLLATE ascii_general_ci NOT NULL,
                 FileName varchar(256) NOT NULL,
                 StoredName varchar(256) NOT NULL,
                 Extension varchar(32) NOT NULL,
                 ContentType varchar(128) NOT NULL,
                 FileSize bigint NOT NULL,
                 Bucket varchar(64) NOT NULL,
                 StoragePath varchar(512) NOT NULL,
                 Url varchar(1024) NOT NULL,
                 ThumbnailUrl varchar(1024) NULL,
                 DirectoryId char(36) CHARACTER SET ascii COLLATE ascii_general_ci NULL,
                 Width int NULL,
                 Height int NULL,
                 IsPublic tinyint(1) NOT NULL,
                 DownloadCount int NOT NULL,
                 Description varchar(512) NULL,
                 CreateTime datetime(6) NOT NULL,
                 Creator varchar(64) NULL,
                 UpdateTime datetime(6) NULL,
                 Updator varchar(64) NULL,
                 IsDeleted tinyint(1) NOT NULL DEFAULT 0,
                 DeleteTime datetime(6) NULL,
                 RowVersion timestamp(6) NULL DEFAULT CURRENT_TIMESTAMP(6) ON UPDATE CURRENT_TIMESTAMP(6),
                 PRIMARY KEY (Id),
                 UNIQUE KEY IX_FileItems_StoredName (StoredName),
                 KEY IX_FileItems_DirectoryId (DirectoryId),
                 KEY IX_FileItems_ContentType (ContentType),
                 KEY IX_FileItems_IsDeleted (IsDeleted),
                 CONSTRAINT FK_FileItems_FileDirectories_DirectoryId FOREIGN KEY (DirectoryId) REFERENCES FileDirectories(Id) ON DELETE SET NULL
                ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;
                """);

            migrationBuilder.Sql("""
                CREATE TABLE IF NOT EXISTS FileItemTags (
                 FilesId char(36) CHARACTER SET ascii COLLATE ascii_general_ci NOT NULL,
                 TagsId char(36) CHARACTER SET ascii COLLATE ascii_general_ci NOT NULL,
                 PRIMARY KEY (FilesId, TagsId),
                 KEY IX_FileItemTags_TagsId (TagsId),
                 CONSTRAINT FK_FileItemTags_FileItems_FilesId FOREIGN KEY (FilesId) REFERENCES FileItems(Id) ON DELETE CASCADE,
                 CONSTRAINT FK_FileItemTags_FileTags_TagsId FOREIGN KEY (TagsId) REFERENCES FileTags(Id) ON DELETE CASCADE
                ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 回滚即删表（破坏性）：仅用于全新环境重建，生产禁止执行 Down。
            migrationBuilder.DropTable(name: "FileItemTags");
            migrationBuilder.DropTable(name: "FileItems");
            migrationBuilder.DropTable(name: "FileTags");
            migrationBuilder.DropTable(name: "FileDirectories");
        }
    }
}
