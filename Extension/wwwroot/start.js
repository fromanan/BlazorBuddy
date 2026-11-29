async function startBlazorBuddy() {
    const loader = document.getElementById("startup-loader");
    // Give the browser a paint before WASM startup can occupy the main thread.
    // A background dashboard tab may not receive animation frames.
    await new Promise(resolve => {
        const fallback = setTimeout(resolve, 100);
        requestAnimationFrame(() => requestAnimationFrame(() => {
            clearTimeout(fallback);
            resolve();
        }));
    });

    try {
        await Blazor.start({
            loadBootResource: (_, __, defaultUri) => defaultUri.replace("_framework/", "runtime/")
        });
    } catch (error) {
        const message = document.createElement("p");
        message.setAttribute("role", "alert");
        message.textContent = "Could not start BlazorBuddy: " + error.message;
        document.getElementById("app").replaceChildren(message);
        console.error(error);
    } finally {
        loader.remove();
    }
}

startBlazorBuddy();
