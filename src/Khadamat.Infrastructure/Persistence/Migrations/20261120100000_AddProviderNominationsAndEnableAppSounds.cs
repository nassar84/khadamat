using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Khadamat.Infrastructure.Persistence.Migrations
{
    [Migration("20261120100000_AddProviderNominationsAndEnableAppSounds")]
    public partial class AddProviderNominationsAndEnableAppSounds : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1. Add EnableAppSounds to AppSettings if missing
            migrationBuilder.Sql(@"
                IF NOT EXISTS (SELECT * FROM sys.columns WHERE object_id = OBJECT_ID(N'[AppSettings]') AND name = 'EnableAppSounds')
                BEGIN
                    ALTER TABLE [AppSettings] ADD [EnableAppSounds] bit NOT NULL DEFAULT 1;
                END
            ");

            // 2. Create ProviderNominations table if missing
            migrationBuilder.Sql(@"
                IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'ProviderNominations')
                BEGIN
                    CREATE TABLE [ProviderNominations] (
                        [Id] int IDENTITY(1,1) NOT NULL PRIMARY KEY,
                        [ProviderName] nvarchar(200) NOT NULL,
                        [PhoneNumber] nvarchar(50) NOT NULL,
                        [Profession] nvarchar(200) NOT NULL,
                        [City] nvarchar(200) NULL,
                        [Notes] nvarchar(max) NULL,
                        [NominatedByUserId] nvarchar(450) NULL,
                        [NominatedByName] nvarchar(200) NULL,
                        [NominatedByPhone] nvarchar(50) NULL,
                        [Status] nvarchar(50) NOT NULL DEFAULT N'جديد',
                        [AdminNotes] nvarchar(max) NULL,
                        [ContactedAt] datetime2 NULL,
                        [CreatedAt] datetime2 NOT NULL DEFAULT GETUTCDATE(),
                        [UpdatedAt] datetime2 NULL,
                        [IsDeleted] bit NOT NULL DEFAULT 0
                    );
                    CREATE INDEX [IX_ProviderNominations_PhoneNumber] ON [ProviderNominations] ([PhoneNumber]);
                    CREATE INDEX [IX_ProviderNominations_Status] ON [ProviderNominations] ([Status]);
                    CREATE INDEX [IX_ProviderNominations_CreatedAt] ON [ProviderNominations] ([CreatedAt]);
                END
            ");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
                IF EXISTS (SELECT * FROM sys.tables WHERE name = 'ProviderNominations')
                BEGIN
                    DROP TABLE [ProviderNominations];
                END
            ");
        }
    }
}
