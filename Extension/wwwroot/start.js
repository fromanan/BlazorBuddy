Blazor.start({
    loadBootResource: (_, __, defaultUri) => defaultUri.replace("_framework/", "runtime/")
}).catch(error => {
    document.querySelector("#app").textContent = "Could not start BlazorBuddy: " + error.message;
    console.error(error);
});
