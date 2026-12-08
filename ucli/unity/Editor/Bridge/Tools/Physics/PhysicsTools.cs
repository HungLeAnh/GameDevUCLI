using System;

namespace Ucli.Editor.Bridge.Tools
{
    /// <summary>The `phys.*` wire types. A handler that throws (a malformed number, say) answers a tool error naming its action.</summary>
    internal static class PhysicsTools
    {
        public static void Register(BridgeToolTable table)
        {
            table.Register("phys.get-settings", Guard("get_settings", PhysicsSettingsOps.GetSettings), "dimension");
            table.Register("phys.set-settings", Guard("set_settings", PhysicsSettingsOps.SetSettings), "dimension", "settings");
            table.Register("phys.get-collision-matrix", Guard("get_collision_matrix", PhysicsSettingsOps.GetCollisionMatrix), "dimension");
            table.Register("phys.set-collision-matrix", Guard("set_collision_matrix", PhysicsSettingsOps.SetCollisionMatrix), "dimension", "layer_a", "layer_b", "collide");

            table.Register("phys.create-physics-material", Guard("create_physics_material", PhysicsMaterialOps.Create),
                "name", "path", "dimension", "dynamic_friction", "static_friction", "friction", "bounciness", "friction_combine", "bounce_combine");
            table.Register("phys.configure-physics-material", Guard("configure_physics_material", PhysicsMaterialOps.Configure), "path", "dimension", "properties");
            table.Register("phys.assign-physics-material", Guard("assign_physics_material", PhysicsMaterialOps.Assign),
                "target", "material_path", "search_method", "collider_type", "component_index");

            table.Register("phys.add-joint", Guard("add_joint", JointOps.Add), "target", "joint_type", "search_method", "dimension", "connected_body", "properties");
            table.Register("phys.configure-joint", Guard("configure_joint", JointOps.Configure),
                "target", "search_method", "joint_type", "component_index", "motor", "limits", "spring", "drive", "properties");
            table.Register("phys.remove-joint", Guard("remove_joint", JointOps.Remove), "target", "search_method", "joint_type", "component_index");

            table.Register("phys.raycast", Guard("raycast", QueryOps.Raycast), "dimension", "origin", "direction", "max_distance", "layer_mask", "query_trigger_interaction");
            table.Register("phys.raycast-all", Guard("raycast_all", QueryOps.RaycastAll), "dimension", "origin", "direction", "max_distance", "layer_mask", "query_trigger_interaction");
            table.Register("phys.linecast", Guard("linecast", QueryOps.Linecast), "dimension", "start", "end", "layer_mask", "query_trigger_interaction");
            table.Register("phys.shapecast", Guard("shapecast", QueryOps.Shapecast),
                "dimension", "shape", "size", "origin", "direction", "max_distance", "layer_mask", "query_trigger_interaction", "point1", "point2", "height", "capsule_direction", "angle");
            table.Register("phys.overlap", Guard("overlap", QueryOps.Overlap), "dimension", "shape", "position", "size", "layer_mask");

            table.Register("phys.apply-force", Guard("apply_force", RigidbodyOps.ApplyForce),
                "target", "search_method", "dimension", "force_type", "force", "torque", "force_mode", "position",
                "explosion_force", "explosion_position", "explosion_radius", "upwards_modifier");
            table.Register("phys.get-rigidbody", Guard("get_rigidbody", RigidbodyOps.Get), "target", "search_method", "dimension");
            table.Register("phys.configure-rigidbody", Guard("configure_rigidbody", RigidbodyOps.Configure), "target", "search_method", "dimension", "properties");

            table.Register("phys.validate", Guard("validate", ValidateOps.Run), "target", "search_method", "dimension", "page_size", "cursor");
            table.Register("phys.simulate-step", Guard("simulate_step", SimulateOps.Step), "dimension", "steps", "step_size", "target", "search_method");
        }

        private static BridgeToolTable.Handler Guard(string action, BridgeToolTable.Handler handler) => parameters =>
        {
            try
            {
                return handler(parameters ?? new Newtonsoft.Json.Linq.JObject());
            }
            catch (Exception ex)
            {
                return UcliToolResult.Fail($"Error in action '{action}': {ex.Message}");
            }
        };
    }
}
