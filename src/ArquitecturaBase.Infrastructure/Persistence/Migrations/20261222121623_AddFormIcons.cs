using ArquitecturaBase.Infrastructure.Persistence.Extensions;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ArquitecturaBase.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddFormIcons : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Icon",
                table: "FormFolders",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Icon",
                table: "FormDefinitions",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Icon",
                table: "BusinessFormCatalogs",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            // IW1-B: every menu keeps its drawing as the closest emoji. The lock is the one every folder write takes, so what the previous
            // version writes while the bundle runs waits for the commit; MenuIcon stays for that version and leaves in the next deployment.
            // «folder» is the default of a folder without an emoji. Single-line SQL: no line break of the checkout reaches it.
            migrationBuilder.Sql(AdvisoryLockExtensions.TransactionLockStatement(FoldersAsMenus.FoldersLockKey));
            migrationBuilder.Sql(
                "UPDATE \"FormFolders\" f SET \"Icon\" = m.\"Icon\" FROM (VALUES "
                + "('truck', '🚚'), ('package', '📦'), ('receipt', '🧾'), ('users', '👥'), ('calendar', '📅'), ('clipboard', '📋'), "
                + "('chart', '📊'), ('wrench', '🔧'), ('store', '🏪'), ('leaf', '🍃'), ('file', '📄'), ('folder-open', '📂'), "
                + "('file-text', '📝'), ('files', '🗃️'), ('clipboard-list', '📋'), ('clipboard-check', '✅'), "
                + "('notebook-pen', '📓'), ('book', '📕'), ('book-open', '📖'), ('bookmark', '🔖'), ('archive', '🗄️'), "
                + "('inbox', '📥'), ('layers', '📚'), ('tag', '🏷️'), ('star', '⭐'), ('flag', '🚩'), ('bell', '🔔'), ('heart', '❤️'), "
                + "('pin', '📌'), ('paperclip', '📎'), ('sticky-note', '🗒️'), ('user', '👤'), ('user-plus', '👤'), "
                + "('user-check', '👤'), ('contact', '📇'), ('id-card', '🪪'), ('handshake', '🤝'), ('briefcase', '💼'), "
                + "('graduation-cap', '🎓'), ('person-standing', '🧍'), ('baby', '👶'), ('hand-helping', '🤲'), ('smile', '🙂'), "
                + "('boxes', '📦'), ('package-open', '📦'), ('package-check', '📦'), ('container', '🚢'), ('warehouse', '🏭'), "
                + "('forklift', '🏗️'), ('map-pin', '📍'), ('map', '🗺️'), ('route', '🛣️'), ('navigation', '🧭'), ('signpost', '🪧'), "
                + "('fuel', '⛽'), ('car', '🚗'), ('bus', '🚌'), ('bike', '🚲'), ('ship', '🚢'), ('plane', '✈️'), "
                + "('train-front', '🚆'), ('shopping-cart', '🛒'), ('shopping-bag', '🛍️'), ('wallet', '👛'), ('banknote', '💵'), "
                + "('credit-card', '💳'), ('landmark', '🏛️'), ('calculator', '🧮'), ('coins', '🪙'), ('hand-coins', '💰'), "
                + "('piggy-bank', '🐷'), ('dollar', '💲'), ('percent', '📈'), ('scale', '⚖️'), ('ticket', '🎫'), ('gift', '🎁'), "
                + "('barcode', '🏷️'), ('qr-code', '📱'), ('sprout', '🌱'), ('wheat', '🌾'), ('tractor', '🚜'), ('trees', '🌳'), "
                + "('tree-pine', '🌲'), ('tree', '🌳'), ('shrub', '🌿'), ('flower', '🌸'), ('leafy-green', '🥬'), ('apple', '🍎'), "
                + "('grape', '🍇'), ('citrus', '🍊'), ('cherry', '🍒'), ('carrot', '🥕'), ('bean', '🫘'), ('beef', '🥩'), "
                + "('milk', '🥛'), ('egg', '🥚'), ('fish', '🐟'), ('bird', '🐦'), ('rabbit', '🐇'), ('squirrel', '🐿️'), "
                + "('paw-print', '🐾'), ('bug', '🐛'), ('shovel', '⛏️'), ('mountain', '⛰️'), ('waves', '🌊'), ('cloud-rain', '🌧️'), "
                + "('cloud-sun', '🌤️'), ('storm', '⛈️'), ('snowflake', '❄️'), ('wind', '💨'), ('sun', '☀️'), ('droplet', '💧'), "
                + "('droplets', '💦'), ('thermometer', '🌡️'), ('calendar-days', '📆'), ('calendar-check', '📅'), "
                + "('calendar-clock', '📅'), ('calendar-range', '🗓️'), ('clock', '🕒'), ('timer', '⏱️'), ('alarm-clock', '⏰'), "
                + "('hourglass', '⏳'), ('history', '🕒'), ('watch', '⌚'), ('sunrise', '🌅'), ('sunset', '🌇'), ('moon', '🌙'), "
                + "('hammer', '🔨'), ('settings', '⚙️'), ('cog', '⚙️'), ('drill', '🔩'), ('paint-roller', '🎨'), "
                + "('paintbrush', '🖌️'), ('ruler', '📏'), ('scissors', '✂️'), ('pickaxe', '⛏️'), ('axe', '🪓'), ('plug', '🔌'), "
                + "('cable', '🔌'), ('zap', '⚡'), ('battery', '🔋'), ('lightbulb', '💡'), ('factory', '🏭'), ('hard-hat', '👷'), "
                + "('construction', '🚧'), ('heart-pulse', '❤️'), ('stethoscope', '🩺'), ('pill', '💊'), ('syringe', '💉'), "
                + "('bandage', '🩹'), ('hospital', '🏥'), ('ambulance', '🚑'), ('shield', '🛡️'), ('shield-check', '🛡️'), "
                + "('shield-alert', '🛡️'), ('lock', '🔒'), ('key', '🔑'), ('siren', '🚨'), ('flame', '🔥'), ('extinguisher', '🧯'), "
                + "('alert', '⚠️'), ('chart-bar', '📊'), ('chart-pie', '📊'), ('chart-line', '📈'), ('trending-up', '📈'), "
                + "('trending-down', '📉'), ('activity', '📈'), ('target', '🎯'), ('gauge', '🎛️'), ('table', '📋'), "
                + "('spreadsheet', '📊'), ('database', '💾'), ('list-checks', '✅'), ('list-todo', '📋'), ('kanban', '📋'), "
                + "('sigma', '🧮'), ('presentation', '📊'), ('mail', '✉️'), ('phone', '📞'), ('smartphone', '📱'), "
                + "('message-circle', '💬'), ('message-square', '💬'), ('megaphone', '📣'), ('send', '📤'), ('globe', '🌐'), "
                + "('wifi', '📶'), ('radio', '📻'), ('camera', '📷'), ('video', '🎥'), ('mic', '🎤'), ('printer', '🖨️'), "
                + "('newspaper', '📰'), ('house', '🏠'), ('building', '🏢'), ('building-2', '🏢'), ('school', '🏫'), ('hotel', '🏨'), "
                + "('utensils', '🍽️'), ('chef-hat', '🧑‍🍳'), ('coffee', '☕'), ('bed', '🛏️'), ('door-open', '🚪'), ('tent', '⛺')"
                + ") AS m(\"Name\", \"Icon\") WHERE f.\"MenuIcon\" = m.\"Name\" AND f.\"ParentId\" IS NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Icon",
                table: "FormFolders");

            migrationBuilder.DropColumn(
                name: "Icon",
                table: "FormDefinitions");

            migrationBuilder.DropColumn(
                name: "Icon",
                table: "BusinessFormCatalogs");
        }
    }
}
