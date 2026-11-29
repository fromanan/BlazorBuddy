(() => {
    function showMenu(event) {
        if (!(event.target instanceof Element)) return;

        const keyboard = event.detail === 0 && event.clientX === 0 && event.clientY === 0;
        const trigger = event.target.closest("[data-context-menu]") ??
            event.target.closest("button")?.querySelector(":scope > [data-context-menu]");
        if (!trigger || !trigger.hasAttribute("data-menu-" + event.type)) return;

        const menuId = trigger.dataset.contextMenu;
        if (!document.getElementById(menuId)) return;

        event.preventDefault();
        event.stopPropagation();
        const anchor = trigger.parentElement.getBoundingClientRect();
        blazorContextMenu.ManualShow(
            menuId,
            keyboard ? anchor.left : event.clientX,
            keyboard ? anchor.bottom : event.clientY
        );
    }

    window.blazorBuddyMenus = {
        hideFor(item) {
            const menu = item.closest(".blazor-context-menu__wrapper");
            return menu ? blazorContextMenu.Hide(menu.id) : Promise.resolve();
        }
    };

    for (const eventName of ["click", "contextmenu", "dblclick"])
        document.addEventListener(eventName, showMenu, true);
})();
